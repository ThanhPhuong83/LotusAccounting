using System.Data;
using System.Net;
using System.Text.Json;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Chiến dịch email / SMS quảng cáo và đồng ý nhận quảng cáo (232). Chỉ gửi cho địa chỉ đã đồng ý trước (crm_consents opt_in), kiểm lại lúc gửi;
/// nhãn, khung giờ SMS, giới hạn 24 giờ theo cấu hình đơn vị (mặc định NĐ 91/2020). Tác vụ nền "crm-campaigns" gửi theo lượt; trang từ chối công khai
/// /api/public/unsubscribe/{token} ghi từ chối ngay và gửi thư xác nhận (không chứa quảng cáo).
/// </summary>
public static class CrmCampaignEndpoints
{
    private const string SettingsCols = """
        company_id as "CompanyId", label as "Label", sms_from_hour as "SmsFromHour", sms_to_hour as "SmsToHour", max_sms_per_day as "MaxSmsPerDay",
        max_email_per_day as "MaxEmailPerDay", sender_name as "SenderName", sender_phone as "SenderPhone", sender_email as "SenderEmail", sender_address as "SenderAddress",
        sender_website as "SenderWebsite", sms_optout_text as "SmsOptoutText", legal_basis as "LegalBasis"
        """;

    public static async Task<MarketingSettings> SettingsAsync(IDbConnection conn, int companyId, IDbTransaction? tx = null)
        => await conn.QuerySingleOrDefaultAsync<MarketingSettings>($"select {SettingsCols} from crm_marketing_settings where company_id = @companyId", new { companyId }, tx)
           ?? new MarketingSettings { CompanyId = companyId };

    /// <summary>Ghi đồng ý / từ chối: cập nhật trạng thái hiện tại + thêm lịch sử.</summary>
    public static async Task SetConsentAsync(IDbConnection conn, IDbTransaction? tx, int companyId, ConsentInput c, string source, int? userId, int? campaignId = null)
    {
        await conn.ExecuteAsync("""
            insert into crm_consents(company_id, channel, address, status, method, evidence, partner_id, contact_id, lead_id, updated_by)
            values (@companyId, @Channel, @Address, @Status, @Method, @Evidence, @PartnerId, @ContactId, @LeadId, @userId)
            on conflict (company_id, channel, address) do update set status = excluded.status, method = excluded.method, evidence = excluded.evidence,
                partner_id = coalesce(excluded.partner_id, crm_consents.partner_id), contact_id = coalesce(excluded.contact_id, crm_consents.contact_id),
                lead_id = coalesce(excluded.lead_id, crm_consents.lead_id), updated_by = excluded.updated_by, updated_at = now()
            """, new { companyId, c.Channel, c.Address, c.Status, c.Method, c.Evidence, c.PartnerId, c.ContactId, c.LeadId, userId }, tx);
        await conn.ExecuteAsync("""
            insert into crm_consent_events(company_id, channel, address, status, method, evidence, source, campaign_id, user_id)
            values (@companyId, @Channel, @Address, @Status, @Method, @Evidence, @source, @campaignId, @userId)
            """, new { companyId, c.Channel, c.Address, c.Status, c.Method, c.Evidence, source, campaignId, userId }, tx);
    }

    public static void Map(RouteGroupBuilder api, IConfiguration cfg)
    {
        var g = api.MapGroup("/crm/marketing").RequireAuthorization().CompanyScope();

        g.MapGet("/settings", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var s = await SettingsAsync(conn, ctx.CompanyId());
            var sms = await SmsSender.SettingsAsync(conn, ctx.CompanyId());
            return Results.Ok(new
            {
                settings = s, sms_sender = sms?.Sender, public_url_set = !string.IsNullOrWhiteSpace(cfg["App:PublicBaseUrl"]),
                opt_in_methods = MarketingRules.OptInMethods, opt_out_methods = MarketingRules.OptOutMethods,
                problems = new { email = MarketingRules.StartProblems("email", s, sms?.Sender, cfg["App:PublicBaseUrl"]), sms = MarketingRules.StartProblems("sms", s, sms?.Sender, cfg["App:PublicBaseUrl"]) },
            });
        }).RequirePerm(Perm.CrmView);

        g.MapPut("/settings", async (HttpContext ctx, Db db, MarketingSettingsInput input) =>
        {
            var s = MarketingRules.ValidateSettings(ctx.CompanyId(), input);
            await using var conn = await db.OpenAsync();
            await conn.ExecuteAsync("""
                insert into crm_marketing_settings(company_id, label, sms_from_hour, sms_to_hour, max_sms_per_day, max_email_per_day, sender_name, sender_phone, sender_email,
                    sender_address, sender_website, sms_optout_text, legal_basis, updated_by)
                values (@CompanyId, @Label, @SmsFromHour, @SmsToHour, @MaxSmsPerDay, @MaxEmailPerDay, @SenderName, @SenderPhone, @SenderEmail, @SenderAddress, @SenderWebsite,
                    @SmsOptoutText, @LegalBasis, @uid)
                on conflict (company_id) do update set label = excluded.label, sms_from_hour = excluded.sms_from_hour, sms_to_hour = excluded.sms_to_hour,
                    max_sms_per_day = excluded.max_sms_per_day, max_email_per_day = excluded.max_email_per_day, sender_name = excluded.sender_name,
                    sender_phone = excluded.sender_phone, sender_email = excluded.sender_email, sender_address = excluded.sender_address, sender_website = excluded.sender_website,
                    sms_optout_text = excluded.sms_optout_text, legal_basis = excluded.legal_basis, updated_by = excluded.updated_by, updated_at = now()
                """, new { s.CompanyId, s.Label, s.SmsFromHour, s.SmsToHour, s.MaxSmsPerDay, s.MaxEmailPerDay, s.SenderName, s.SenderPhone, s.SenderEmail, s.SenderAddress,
                    s.SenderWebsite, s.SmsOptoutText, s.LegalBasis, uid = ctx.UserId() });
            return Results.Ok();
        }).RequirePerm(Perm.SysAdmin);

        // ---------- Đồng ý nhận quảng cáo ----------
        g.MapGet("/consents", async (HttpContext ctx, Db db, string? channel, string? status, string? q) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select c.id, c.channel, c.address, c.status, c.method, c.evidence, c.partner_id, p.code as partner_code, p.name as partner_name, c.contact_id,
                       ct.full_name as contact_name, c.lead_id, u.full_name as updated_by_name, c.updated_at
                from crm_consents c left join partners p on p.id = c.partner_id left join crm_contacts ct on ct.id = c.contact_id left join users u on u.id = c.updated_by
                where c.company_id = @companyId and (@channel::text is null or c.channel = @channel) and (@status::text is null or c.status = @status)
                  and (@q::text is null or c.address ilike '%' || @q || '%' or p.name ilike '%' || @q || '%' or ct.full_name ilike '%' || @q || '%')
                order by c.updated_at desc limit 1000
                """, new { companyId = ctx.CompanyId(), channel = Nz(channel), status = Nz(status), q = Nz(q) }));
        }).RequirePerm(Perm.CrmView);

        g.MapGet("/consents/history", async (HttpContext ctx, Db db, string channel, string address) =>
        {
            var addr = MarketingRules.Normalize(channel, address) ?? throw new ErpException("Địa chỉ không hợp lệ.");
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select e.id, e.status, e.method, e.evidence, e.source, c.code as campaign_code, u.full_name as user_name, e.at
                from crm_consent_events e left join crm_campaigns c on c.id = e.campaign_id left join users u on u.id = e.user_id
                where e.company_id = @companyId and e.channel = @channel and e.address = @addr order by e.id desc
                """, new { companyId = ctx.CompanyId(), channel, addr }));
        }).RequirePerm(Perm.CrmView);

        g.MapPost("/consents", async (HttpContext ctx, Db db, ConsentInput input) =>
        {
            var c = MarketingRules.ValidateConsent(input);
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            if (c.PartnerId is int pid && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from partners where id = @pid and company_id = @companyId)", new { pid, companyId }, tx))
                throw new ErpException("Khách hàng không thuộc đơn vị.");
            if (c.ContactId is int cid && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from crm_contacts where id = @cid and company_id = @companyId)", new { cid, companyId }, tx))
                throw new ErpException("Người liên hệ không thuộc đơn vị.");
            await SetConsentAsync(conn, tx, companyId, c, "user", ctx.UserId());
            await tx.CommitAsync();
            return Results.Ok(new { address = c.Address });
        }).RequirePerm(Perm.CrmEdit);

        // ---------- Chiến dịch ----------
        g.MapGet("/campaigns", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select c.id, c.code, c.name, c.channel, c.subject, c.status, c.last_error, c.started_at, c.finished_at, c.created_at, u.full_name as created_by_name,
                       count(r.id)::int as total, count(r.id) filter (where r.status = 'sent')::int as sent, count(r.id) filter (where r.status = 'pending')::int as pending,
                       count(r.id) filter (where r.status = 'skipped')::int as skipped, count(r.id) filter (where r.status = 'failed')::int as failed
                from crm_campaigns c left join crm_campaign_recipients r on r.campaign_id = c.id left join users u on u.id = c.created_by
                where c.company_id = @companyId group by c.id, u.full_name order by c.id desc
                """, new { companyId = ctx.CompanyId() }));
        }).RequirePerm(Perm.CrmView);

        g.MapGet("/campaigns/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var c = await conn.QuerySingleOrDefaultAsync("select * from crm_campaigns where id = @id and company_id = @companyId", new { id, companyId = ctx.CompanyId() })
                ?? throw new ErpException("Không tìm thấy chiến dịch.", 404);
            var recipients = await conn.QueryAsync("""
                select r.id, r.address, r.name, r.partner_id, p.code as partner_code, p.name as partner_name, r.status, r.reason, r.sent_at,
                       coalesce(cs.status, 'none') as consent
                from crm_campaign_recipients r left join partners p on p.id = r.partner_id
                left join crm_consents cs on cs.company_id = @companyId and cs.channel = @channel and cs.address = r.address
                where r.campaign_id = @id order by r.id limit 5000
                """, new { id, companyId = ctx.CompanyId(), channel = (string)c.channel });
            return Results.Ok(new { campaign = c, audience = JsonSerializer.Deserialize<JsonElement>((string)c.audience), recipients });
        }).RequirePerm(Perm.CrmView);

        g.MapPost("/campaigns", (HttpContext ctx, Db db, CampaignInput input) => SaveAsync(ctx, db, null, input)).RequirePerm(Perm.CrmEdit).RequirePerm(Perm.CrmAll);
        g.MapPut("/campaigns/{id:int}", (HttpContext ctx, Db db, int id, CampaignInput input) => SaveAsync(ctx, db, id, input)).RequirePerm(Perm.CrmEdit).RequirePerm(Perm.CrmAll);

        // Lập danh sách người nhận theo nguồn / bộ lọc (chỉ khi nháp). Người chưa đồng ý vẫn vào danh sách để thấy, lúc gửi sẽ bỏ qua.
        g.MapPost("/campaigns/{id:int}/prepare", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var c = await conn.QuerySingleOrDefaultAsync("select channel, status, audience from crm_campaigns where id = @id and company_id = @companyId for update", new { id, companyId }, tx)
                ?? throw new ErpException("Không tìm thấy chiến dịch.", 404);
            if ((string)c.status != "draft") throw new ErpException("Chỉ lập danh sách khi chiến dịch còn nháp.");
            var a = JsonSerializer.Deserialize<CampaignAudience>((string)c.audience, JsonOpts) ?? new CampaignAudience();
            int[]? segIds = null;
            if (a.Segment is not null)
                segIds = (await CrmExtraEndpoints.SegmentsAsync(conn, companyId, CrmCareService.Today(), 12)).Where(s => s.Segment == a.Segment).Select(s => s.PartnerId).ToArray();
            string channel = c.channel;
            var p = new { companyId, group = a.PartnerGroupId, segIds, filtered = a.PartnerGroupId is not null || a.Segment is not null };
            var rows = new List<(string Addr, string? Name, int? Partner, int? Contact, int? Lead)>();
            const string pf = "p.company_id = @companyId and p.is_active and (@group::int is null or p.group_id = @group) and (@segIds::int[] is null or p.id = any(@segIds))";
            if (a.Contacts)
                foreach (var r in await conn.QueryAsync($"""
                    select c.id, c.full_name, c.email, coalesce(nullif(c.mobile, ''), c.phone) as phone, p.id as partner_id
                    from crm_contacts c join partners p on p.id = c.partner_id where c.company_id = @companyId and c.is_active and {pf} order by c.is_primary desc, c.id
                    """, p, tx))
                    rows.Add((channel == "email" ? r.email : r.phone, r.full_name, r.partner_id, r.id, null));
            if (a.Partners)
                foreach (var r in await conn.QueryAsync($"select p.id, p.name, p.email, p.phone from partners p where {pf} and p.is_customer order by p.code", p, tx))
                    rows.Add((channel == "email" ? r.email : r.phone, r.name, r.id, null, null));
            if (a.Leads && !p.filtered)
                foreach (var r in await conn.QueryAsync("""
                    select l.id, coalesce(l.full_name, l.company_name) as name, l.email, l.phone from crm_leads l
                    where l.company_id = @companyId and l.status not in ('converted', 'disqualified') order by l.id
                    """, p, tx))
                    rows.Add((channel == "email" ? r.email : r.phone, r.name, null, null, r.id));
            await conn.ExecuteAsync("delete from crm_campaign_recipients where campaign_id = @id", new { id }, tx);
            var seen = new HashSet<string>();
            var invalid = 0;
            foreach (var r in rows)
            {
                var addr = MarketingRules.Normalize(channel, r.Addr);
                if (addr is null) { if (!string.IsNullOrWhiteSpace(r.Addr)) invalid++; continue; }
                if (!seen.Add(addr)) continue;
                await conn.ExecuteAsync("""
                    insert into crm_campaign_recipients(campaign_id, address, name, partner_id, contact_id, lead_id) values (@id, @addr, @Name, @Partner, @Contact, @Lead)
                    """, new { id, addr, r.Name, r.Partner, r.Contact, r.Lead }, tx);
            }
            var stat = await conn.QuerySingleAsync("""
                select count(*)::int as total, count(cs.id) filter (where cs.status = 'opt_in')::int as opt_in, count(cs.id) filter (where cs.status = 'opt_out')::int as opt_out
                from crm_campaign_recipients r left join crm_consents cs on cs.company_id = @companyId and cs.channel = @channel and cs.address = r.address
                where r.campaign_id = @id
                """, new { id, companyId, channel }, tx);
            await tx.CommitAsync();
            return Results.Ok(new { stat.total, stat.opt_in, stat.opt_out, no_consent = (int)stat.total - (int)stat.opt_in - (int)stat.opt_out, invalid });
        }).RequirePerm(Perm.CrmEdit).RequirePerm(Perm.CrmAll);

        g.MapPost("/campaigns/{id:int}/start", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var c = await conn.QuerySingleOrDefaultAsync("select code, channel, status from crm_campaigns where id = @id and company_id = @companyId for update", new { id, companyId }, tx)
                ?? throw new ErpException("Không tìm thấy chiến dịch.", 404);
            if ((string)c.status is not ("draft" or "paused")) throw new ErpException("Chỉ gửi chiến dịch nháp hoặc đang tạm dừng.");
            string channel = c.channel;
            var s = await SettingsAsync(conn, companyId, tx);
            var sms = await SmsSender.SettingsAsync(conn, companyId);
            var problems = MarketingRules.StartProblems(channel, s, sms?.Sender, cfg["App:PublicBaseUrl"]);
            if (channel == "sms" && sms is not { Enabled: true }) problems.Add("Chưa bật kênh SMS (Hệ thống › Cấu hình SMS / Zalo).");
            if (channel == "sms" && sms is { Provider: "zalo_zns" }) problems.Add("Kênh tin nhắn đang là Zalo ZNS (chỉ gửi theo mẫu được duyệt) — chiến dịch SMS cần nhà cung cấp SMS.");
            if (channel == "email")
            {
                try { Mailer.EnsureReady(await Mailer.LoadAsync(conn, companyId)); } catch (ErpException ex) { problems.Add(ex.Message); }
            }
            if (problems.Count > 0) throw new ErpException(string.Join(" ", problems));
            if (await conn.ExecuteScalarAsync<int>("select count(*) from crm_campaign_recipients where campaign_id = @id and status = 'pending'", new { id }, tx) == 0)
                throw new ErpException("Chưa có người nhận — bấm Lập danh sách người nhận.");
            await conn.ExecuteAsync("update crm_campaigns set status = 'sending', last_error = null, started_at = coalesce(started_at, now()), updated_at = now() where id = @id", new { id }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "start", "crm-campaign", id.ToString(), (string)c.code);
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.CrmEdit).RequirePerm(Perm.CrmAll);

        foreach (var (path, fromStates, toState, label) in new[] { ("pause", "sending", "paused", "tạm dừng"), ("cancel", "draft,sending,paused", "cancelled", "huỷ") })
            g.MapPost("/campaigns/{id:int}/" + path, async (HttpContext ctx, Db db, int id) =>
            {
                await using var conn = await db.OpenAsync();
                var n = await conn.ExecuteAsync($"""
                    update crm_campaigns set status = '{toState}', finished_at = case when '{toState}' = 'cancelled' then now() else finished_at end, updated_at = now()
                    where id = @id and company_id = @companyId and status = any(@from)
                    """, new { id, companyId = ctx.CompanyId(), from = fromStates.Split(',') });
                if (n == 0) throw new ErpException($"Không {label} được chiến dịch ở trạng thái hiện tại.");
                await Audit.WriteAsync(conn, null, ctx.CompanyId(), ctx.UserId(), path, "crm-campaign", id.ToString());
                return Results.Ok();
            }).RequirePerm(Perm.CrmEdit).RequirePerm(Perm.CrmAll);

        g.MapPost("/campaigns/run", async (HttpContext ctx, CrmCampaignService svc) => Results.Ok(new { sent = await svc.RunCompanyAsync(ctx.CompanyId(), CancellationToken.None) }))
            .RequirePerm(Perm.CrmEdit).RequirePerm(Perm.CrmAll);

        // ---------- Trang từ chối công khai (liên kết trong thư) ----------
        api.MapGet("/public/unsubscribe/{token:guid}", async (Db db, Guid token) =>
        {
            await using var conn = await db.OpenAsync();
            var r = await RecipientAsync(conn, token);
            if (r is null) return Html("Liên kết không hợp lệ", "<p>Liên kết từ chối không hợp lệ hoặc đã hết hạn.</p>", 404);
            // GET chỉ hiện nút xác nhận (trình quét liên kết của hộp thư không tự từ chối thay người nhận); POST mới ghi.
            return Html("Từ chối nhận thư quảng cáo", $"""
                <p>Địa chỉ: <b>{WebUtility.HtmlEncode((string)r.address)}</b></p>
                <p>Bấm nút dưới đây để từ chối nhận <b>tất cả</b> thư quảng cáo từ {WebUtility.HtmlEncode((string?)r.sender_name ?? (string)r.company_name)}.</p>
                <form method="post"><button type="submit" style="padding:8px 16px">Từ chối nhận thư quảng cáo</button></form>
                """);
        }).AllowAnonymous();

        api.MapPost("/public/unsubscribe/{token:guid}", async (Db db, CrmCampaignService svc, Guid token) =>
        {
            await using var conn = await db.OpenAsync();
            var r = await RecipientAsync(conn, token);
            if (r is null) return Html("Liên kết không hợp lệ", "<p>Liên kết từ chối không hợp lệ hoặc đã hết hạn.</p>", 404);
            var at = await svc.OptOutByLinkAsync(conn, r);
            return Html("Đã nhận yêu cầu từ chối", $"""
                <p>Đã nhận yêu cầu từ chối nhận thư quảng cáo của <b>{WebUtility.HtmlEncode((string)r.address)}</b> lúc {at:HH:mm dd'/'MM'/'yyyy}.</p>
                <p>Chúng tôi đã ngừng gửi thư quảng cáo tới địa chỉ này từ thời điểm trên.</p>
                """);
        }).AllowAnonymous().DisableAntiforgery();
    }

    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    private static string? Nz(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static IResult Html(string title, string body, int status = 200)
        => Results.Content($"""
            <!doctype html><html lang="vi"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>{WebUtility.HtmlEncode(title)}</title></head>
            <body style="font-family:Arial,sans-serif;max-width:560px;margin:40px auto;padding:0 16px;color:#222"><h2>{WebUtility.HtmlEncode(title)}</h2>{body}</body></html>
            """, "text/html; charset=utf-8", System.Text.Encoding.UTF8, status);

    private static Task<dynamic?> RecipientAsync(IDbConnection conn, Guid token)
        => conn.QuerySingleOrDefaultAsync("""
            select r.id, r.address, r.partner_id, r.contact_id, r.lead_id, c.id as campaign_id, c.code, c.channel, c.company_id, co.name as company_name, ms.sender_name
            from crm_campaign_recipients r join crm_campaigns c on c.id = r.campaign_id join companies co on co.id = c.company_id
            left join crm_marketing_settings ms on ms.company_id = c.company_id
            where r.token = @token and c.channel = 'email'
            """, new { token });

    private static async Task<IResult> SaveAsync(HttpContext ctx, Db db, int? id, CampaignInput input)
    {
        var i = MarketingRules.ValidateCampaign(input);
        var companyId = ctx.CompanyId();
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        if (i.Audience!.PartnerGroupId is int gid && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from partner_groups where id = @gid and company_id = @companyId)", new { gid, companyId }, tx))
            throw new ErpException("Nhóm khách hàng không thuộc đơn vị.");
        var audience = JsonSerializer.Serialize(i.Audience, JsonOpts);
        int cid;
        if (id is null)
        {
            var code = i.Code ?? await CrmEndpoints.NextCode(conn, tx, companyId, "CD", "crm_campaigns");
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from crm_campaigns where company_id = @companyId and code = @code)", new { companyId, code }, tx))
                throw new ErpException($"Mã chiến dịch {code} đã có.");
            cid = await conn.ExecuteScalarAsync<int>("""
                insert into crm_campaigns(company_id, code, name, channel, subject, body, audience, created_by)
                values (@companyId, @code, @Name, @Channel, @Subject, @Body, @audience::jsonb, @uid) returning id
                """, new { companyId, code, i.Name, i.Channel, i.Subject, i.Body, audience, uid = ctx.UserId() }, tx);
        }
        else
        {
            var st = await conn.ExecuteScalarAsync<string?>("select status from crm_campaigns where id = @id and company_id = @companyId for update", new { id, companyId }, tx)
                ?? throw new ErpException("Không tìm thấy chiến dịch.", 404);
            if (st != "draft") throw new ErpException("Chỉ sửa chiến dịch nháp.");
            await conn.ExecuteAsync("""
                update crm_campaigns set name = @Name, channel = @Channel, subject = @Subject, body = @Body, audience = @audience::jsonb, updated_at = now() where id = @id
                """, new { id, i.Name, i.Channel, i.Subject, i.Body, audience }, tx);
            cid = id.Value;
        }
        await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), id is null ? "create" : "update", "crm-campaign", cid.ToString(), i.Name);
        await tx.CommitAsync();
        return Results.Ok(new { id = cid });
    }
}

public sealed class CrmCampaignService(Db db, IConfiguration cfg, ILogger<CrmCampaignService> log)
{
    /// <summary>Số người nhận xử lý mỗi chiến dịch mỗi lượt.</summary>
    public const int Batch = 200;

    public async Task<JobResult> RunDueAsync(CancellationToken ct)
    {
        List<int> companies;
        await using (var conn = await db.OpenAsync())
            companies = (await conn.QueryAsync<int>("select distinct company_id from crm_campaigns where status = 'sending'")).ToList();
        var sent = 0;
        var errors = new List<string>();
        foreach (var c in companies)
        {
            try { sent += await RunCompanyAsync(c, ct); }
            catch (ErpException ex) when (ex.Status == 409) { }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "Chiến dịch CRM đơn vị {CompanyId} lỗi", c);
                errors.Add($"Đơn vị {c}: {ex.Message}");
            }
        }
        return new(sent, sent > 0 ? $"Đã gửi {sent} tin / thư quảng cáo." : null, errors.Count, errors.Count > 0 ? string.Join("\n", errors) : null);
    }

    /// <summary>Gửi một lượt cho các chiến dịch đang gửi của đơn vị. Kiểm lại đồng ý lúc gửi; SMS ngoài khung giờ / người nhận đã đủ số tin 24 giờ → để lượt sau.</summary>
    public async Task<int> RunCompanyAsync(int companyId, CancellationToken ct)
    {
        await using var conn = await db.OpenAsync();
        if (!await conn.ExecuteScalarAsync<bool>("select pg_try_advisory_lock(hashtext('crm-campaign'), @companyId)", new { companyId }))
            throw new ErpException("Chiến dịch đang được gửi, thử lại sau.", 409);
        try
        {
            var s = await CrmCampaignEndpoints.SettingsAsync(conn, companyId);
            var vnNow = TodoDigest.VnNow(DateTime.UtcNow);
            var baseUrl = cfg["App:PublicBaseUrl"]?.TrimEnd('/');
            var sent = 0;
            var campaigns = (await conn.QueryAsync("select id, code, channel, subject, body from crm_campaigns where company_id = @companyId and status = 'sending' order by id", new { companyId })).ToList();
            foreach (var c in campaigns)
            {
                string channel = c.channel;
                int id = c.id;
                var sms = channel == "sms" ? await SmsSender.SettingsAsync(conn, companyId) : null;
                var mail = channel == "email" ? await Mailer.LoadAsync(conn, companyId) : null;
                var problems = MarketingRules.StartProblems(channel, s, sms?.Sender, baseUrl);
                if (channel == "email") { try { Mailer.EnsureReady(mail); } catch (ErpException ex) { problems.Add(ex.Message); } }
                if (channel == "sms" && sms is not { Enabled: true }) problems.Add("Chưa bật kênh SMS.");
                if (problems.Count > 0)
                {
                    await conn.ExecuteAsync("update crm_campaigns set status = 'paused', last_error = @e, updated_at = now() where id = @id", new { id, e = Cut(string.Join(" ", problems), 500) });
                    continue;
                }
                if (channel == "sms" && !MarketingRules.InSmsWindow(s, vnNow)) continue;   // Đ13.6: chờ khung giờ.
                var max = channel == "sms" ? s.MaxSmsPerDay : s.MaxEmailPerDay;
                var list = (await conn.QueryAsync("""
                    select r.id, r.address, r.name, r.partner_id, r.token, p.name as customer, cs.status as consent,
                           (select count(*) from crm_campaign_recipients x join crm_campaigns xc on xc.id = x.campaign_id
                            where xc.company_id = @companyId and xc.channel = @channel and x.address = r.address and x.status = 'sent' and x.sent_at > now() - interval '24 hours')::int as last24
                    from crm_campaign_recipients r left join partners p on p.id = r.partner_id
                    left join crm_consents cs on cs.company_id = @companyId and cs.channel = @channel and cs.address = r.address
                    where r.campaign_id = @id and r.status = 'pending' order by r.id limit @batch
                    """, new { id, companyId, channel, batch = Batch })).ToList();
                foreach (var r in list)
                {
                    ct.ThrowIfCancellationRequested();
                    long rid = r.id;
                    if (r.consent != "opt_in")
                    {
                        await Mark(conn, rid, "skipped", r.consent == "opt_out" ? "Người nhận đã từ chối nhận quảng cáo." : "Chưa có đồng ý nhận quảng cáo trước (NĐ 91/2020 Đ11).");
                        continue;
                    }
                    if (r.last24 >= max) continue;   // Đ13.5: đủ số tin / thư trong 24 giờ → lượt sau.
                    try
                    {
                        if (channel == "sms")
                        {
                            var res = await SmsSender.SendAsync(conn, sms!, "crm-campaign", (string)r.address, MarketingRules.SmsText(s, (string)c.body, (string?)r.name, (string?)r.customer),
                                null, null, (int?)r.partner_id, null, ct);
                            await Mark(conn, rid, res.Status == "sent" ? "sent" : res.Status == "skipped" && res.Error?.Contains("giới hạn") == true ? "pending" : "failed", res.Error);
                            if (res.Status == "sent") sent++;
                            if (res.Status == "skipped" && res.Error?.Contains("giới hạn") == true) break;   // Hết hạn mức tin / ngày của kênh SMS.
                        }
                        else
                        {
                            var url = $"{baseUrl}/api/public/unsubscribe/{(Guid)r.token}";
                            await Mailer.SendAsync(conn, companyId, mail!, "crm-campaign", (string)r.address, MarketingRules.EmailSubject(s, (string)c.subject),
                                MarketingRules.EmailHtml(s, (string)c.body, (string?)r.name, (string?)r.customer, url), ct);
                            await Mark(conn, rid, "sent", null);
                            sent++;
                        }
                    }
                    catch (ErpException ex)
                    {
                        await Mark(conn, rid, "failed", ex.Message);
                    }
                }
                if (await conn.ExecuteScalarAsync<int>("select count(*) from crm_campaign_recipients where campaign_id = @id and status = 'pending'", new { id }) == 0)
                    await conn.ExecuteAsync("update crm_campaigns set status = 'done', finished_at = now(), updated_at = now() where id = @id and status = 'sending'", new { id });
            }
            return sent;
        }
        finally
        {
            await conn.ExecuteAsync("select pg_advisory_unlock(hashtext('crm-campaign'), @companyId)", new { companyId });
        }
    }

    private static string Cut(string s, int n) => s.Length > n ? s[..n] : s;

    private static Task Mark(IDbConnection conn, long id, string status, string? reason)
        => conn.ExecuteAsync("update crm_campaign_recipients set status = @status, reason = @reason, sent_at = case when @status = 'sent' then now() else sent_at end where id = @id",
            new { id, status, reason = reason is null ? null : Cut(reason, 300) });

    /// <summary>Từ chối qua liên kết trong thư: ghi ngay (Đ20.3), gửi thư xác nhận không chứa quảng cáo (thời điểm nhận yêu cầu, thời điểm ngừng gửi).</summary>
    public async Task<DateTime> OptOutByLinkAsync(IDbConnection conn, dynamic r)
    {
        int companyId = r.company_id;
        string address = r.address;
        var already = await conn.ExecuteScalarAsync<string?>("select status from crm_consents where company_id = @companyId and channel = 'email' and address = @address", new { companyId, address });
        var at = TodoDigest.VnNow(DateTime.UtcNow);
        if (already == "opt_out") return at;
        await CrmCampaignEndpoints.SetConsentAsync(conn, null, companyId,
            new ConsentInput("email", address, "opt_out", "link", $"Liên kết từ chối trong thư chiến dịch {r.code}", (int?)r.partner_id, (int?)r.contact_id, (int?)r.lead_id),
            "unsubscribe", null, (int?)r.campaign_id);
        try
        {
            var mail = await Mailer.LoadAsync(conn, companyId);
            if (mail is { Enabled: true })
                await Mailer.SendAsync(conn, companyId, mail, "crm-optout-confirm", address, "Xác nhận đã nhận yêu cầu từ chối nhận thư quảng cáo",
                    $"<p>Chúng tôi đã nhận yêu cầu từ chối nhận thư quảng cáo của địa chỉ {WebUtility.HtmlEncode(address)} lúc {at:HH:mm dd'/'MM'/'yyyy}.</p>"
                    + $"<p>Việc gửi thư quảng cáo tới địa chỉ này đã ngừng từ {at:HH:mm dd'/'MM'/'yyyy}.</p>");
        }
        catch (ErpException ex)
        {
            log.LogWarning("Không gửi được thư xác nhận từ chối tới {Address}: {Error}", address, ex.Message);
        }
        return at;
    }
}
