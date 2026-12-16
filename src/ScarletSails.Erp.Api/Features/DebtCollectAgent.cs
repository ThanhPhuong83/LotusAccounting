using System.Text.Json;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Agent Thu hồi công nợ (254): mỗi lượt xét khách có khoản phải thu quá hạn (TK 131), xếp mức cần nhắc, viết sẵn lời nhắn cho thư nhắc, theo dõi lời hẹn trả. Không tự gửi thư:
/// người dùng xem, sửa rồi mới gửi (mẫu thư và biên bản đối chiếu như chức năng nhắc nợ sẵn có), hoặc ghi lời hẹn, hoặc tạo việc gọi điện.
/// </summary>
public sealed class DebtCollectAgent(Db db, AgentAi ai) : IAgent
{
    public string Code => AgentRules.DebtCollect;
    private const string Account = DebtReminderService.Account;
    private const int MaxItems = 200, MaxAi = 20;

    public void CheckConfig(AgentSetting s)
    {
        DebtCollectRules.Config c;
        try { c = s.ConfigAs<DebtCollectRules.Config>(); }
        catch (JsonException) { throw new ErpException("Cấu hình agent không hợp lệ."); }
        if (c.MinDays is < 1 or > 365) throw new ErpException("Số ngày quá hạn từ 1 đến 365.");
        if (c.RemindDays is < 1 or > 90) throw new ErpException("Số ngày giữa hai lần nhắc từ 1 đến 90.");
        if (c.MinAmount < 0) throw new ErpException("Số tiền tối thiểu không được âm.");
    }

    public async Task<AgentOutcome> RunAsync(AgentContext c)
    {
        var cfg = c.Setting.ConfigAs<DebtCollectRules.Config>();
        var today = TodoDigest.VnNow(DateTime.UtcNow).Date;
        await using var conn = await db.OpenAsync(c.Ct);
        var (kept, justBroken) = await SettlePromisesAsync(conn, c.CompanyId, today);
        var due = (await DebtEndpoints.AgingAsync(conn, c.CompanyId, Account, today, null)).Partners
            .Select(p => (Partner: p, Docs: p.Docs.Where(d => d.DaysOverdue >= cfg.MinDays).ToList())).Where(x => x.Docs.Sum(d => d.Remaining) is var t && t > 0 && t >= cfg.MinAmount).ToDictionary(x => x.Partner.PartnerId);

        var promised = (await conn.QueryAsync<(int Partner, DateTime Date)>("select partner_id, promised_date::timestamp from debt_promises where company_id = @CompanyId and status = 'open'", new { c.CompanyId })).ToDictionary(x => x.Partner, x => x.Date);
        var open = (await conn.QueryAsync<(string Key, int Partner)>("""
            select item_key, (payload->>'partner_id')::int from agent_items where company_id = @CompanyId and agent = @Code and status = 'open'
            """, new { c.CompanyId, Code })).GroupBy(x => x.Partner).ToDictionary(g => g.Key, g => g.Select(x => x.Key).ToArray());
        // Đã gửi thư nhắc ở màn khác (hoặc thư tự động) sau khi agent nêu việc: đóng việc.
        var mailed = (await conn.QueryAsync<(int Partner, DateTime At)>("""
            select (i.payload->>'partner_id')::int, max(r.sent_at)::timestamp from agent_items i join debt_reminders r on r.company_id = i.company_id and r.partner_id = (i.payload->>'partner_id')::int
            where i.company_id = @CompanyId and i.agent = @Code and i.status = 'open' and r.account like @Account || '%' and r.status = 'sent' and r.sent_at > i.created_at group by 1
            """, new { c.CompanyId, Code, Account })).ToDictionary(x => x.Partner, x => x.At);
        foreach (var (pid, keys) in open.ToList())
        {
            if (mailed.TryGetValue(pid, out var at))
            {
                await AgentItems.CloseAsync(conn, null, c.CompanyId, Code, keys, $"Đã gửi thư nhắc ngày {at:dd'/'MM'/'yyyy}.");
                open.Remove(pid);
                continue;
            }
            if (!due.ContainsKey(pid)) await AgentItems.CloseAsync(conn, null, c.CompanyId, Code, keys, "Khách không còn khoản quá hạn.");
            else if (promised.TryGetValue(pid, out var d)) await AgentItems.CloseAsync(conn, null, c.CompanyId, Code, keys, $"Khách hẹn trả ngày {d:dd'/'MM'/'yyyy}.");
        }
        // Vừa xử lý / bỏ qua, hoặc vừa gửi thư nhắc (kể cả thư tự động) trong số ngày đã đặt: chưa nhắc lại.
        var recent = (await conn.QueryAsync<int>("""
            select (payload->>'partner_id')::int from agent_items where company_id = @CompanyId and agent = @Code and status <> 'open' and decided_by is not null and decided_at > now() - make_interval(days => @RemindDays)
            union select partner_id from debt_reminders where company_id = @CompanyId and account like @Account || '%' and status = 'sent' and sent_at > now() - make_interval(days => @RemindDays)
            """, new { c.CompanyId, Code, cfg.RemindDays, Account })).ToHashSet();
        var late = await UsualLateAsync(conn, c.CompanyId, Account, today);
        var sent = (await conn.QueryAsync<(int Partner, int N, DateTime Last)>("""
            select partner_id, count(*)::int, max(sent_at)::timestamp from debt_reminders where company_id = @CompanyId and account like @Account || '%' and status = 'sent' and sent_at > now() - interval '90 days' group by 1
            """, new { c.CompanyId, Account })).ToDictionary(x => x.Partner);
        var failed = (await conn.QueryAsync<(int Partner, DateTime Date, decimal Amount, decimal Received, DateTime Made)>("""
            select distinct on (partner_id) partner_id, promised_date::timestamp, amount, coalesce(received, 0), created_at::timestamp from debt_promises
            where company_id = @CompanyId and status in ('broken', 'kept') order by partner_id, id desc
            """, new { c.CompanyId })).ToDictionary(x => x.Partner);
        var brokenIds = (await conn.QueryAsync<int>("select partner_id from (select distinct on (partner_id) partner_id, status from debt_promises where company_id = @CompanyId and status <> 'cancelled' order by partner_id, id desc) x where status = 'broken'", new { c.CompanyId })).ToHashSet();
        var cases = (await conn.QueryAsync<(int Partner, int N)>("""
            select partner_id, count(*)::int from crm_cases where company_id = @CompanyId and partner_id is not null and status in ('new', 'in_progress', 'waiting_customer') group by 1
            """, new { c.CompanyId })).ToDictionary(x => x.Partner, x => x.N);
        var info = (await conn.QueryAsync<(int Id, decimal? Limit, string? Phone)>("""
            select p.id, p.credit_limit, coalesce(nullif(trim(p.phone), ''), (select coalesce(nullif(k.mobile, ''), nullif(k.phone, '')) from crm_contacts k where k.partner_id = p.id and k.is_active order by k.is_primary desc, k.id limit 1))
            from partners p where p.company_id = @CompanyId and p.id = any(@ids)
            """, new { c.CompanyId, ids = due.Keys.ToArray() })).ToDictionary(x => x.Id);

        string? aiNote = null;
        if (cfg.UseAi && await ai.WhyOffAsync(conn, c.CompanyId) is { } off) (cfg.UseAi, aiNote) = (false, off);
        int put = 0, asked = 0;
        foreach (var (pid, x) in due.OrderByDescending(x => x.Value.Docs.Sum(d => d.Remaining * Math.Min(d.DaysOverdue, 120))))
        {
            c.Ct.ThrowIfCancellationRequested();
            if (promised.ContainsKey(pid) || (recent.Contains(pid) && !justBroken.Contains(pid) && !open.ContainsKey(pid)) || put >= MaxItems) continue;
            var me = info.GetValueOrDefault(pid);
            var s = sent.TryGetValue(pid, out var r) ? r : default;
            var f = new DebtCollectRules.Facts(x.Partner.PartnerName, x.Docs.Sum(d => d.Remaining), x.Docs.Count, x.Docs.Max(d => d.DaysOverdue), x.Partner.Balance, me.Limit, late.TryGetValue(pid, out var l) ? l : null, s.N, s.N > 0 ? s.Last : null,
                brokenIds.Contains(pid) && failed.TryGetValue(pid, out var b) ? new(b.Date, b.Amount, b.Received, b.Made) : null, cases.GetValueOrDefault(pid), MailEndpoints.IsEmail(x.Partner.Email), !string.IsNullOrWhiteSpace(me.Phone));
            var key = open.TryGetValue(pid, out var ks) ? ks[0] : $"p:{pid}:{c.RunId}";
            var note = DebtCollectRules.Note(f);
            var byAi = false;
            if (cfg.UseAi && asked < MaxAi && DebtCollectRules.Next(f) == "email")
            {
                var (text, called, why) = await NoteAsync(conn, c, f, key, pid);
                if (called) asked++;
                aiNote ??= why;
                if (text is not null) (note, byAi) = (text, true);
            }
            await AgentItems.PutAsync(conn, null, c.CompanyId, Code, c.RunId, new("debt", key, DebtCollectRules.Level(f), $"{x.Partner.PartnerCode} — {x.Partner.PartnerName}", DebtCollectRules.Explain(f), f.Overdue, "ar/aging", new
            {
                partner_id = pid, email = x.Partner.Email, phone = me.Phone, next = DebtCollectRules.Next(f), note, note_ai = byAi, facts = FactText(f),
                docs = x.Docs.Take(20).Select(d => new { no = d.DocNo, invoice = d.InvoiceNo, due = d.DueDate, days = d.DaysOverdue, remaining = d.Remaining }),
            }));
            put++;
        }
        var waiting = await conn.ExecuteScalarAsync<int>("select count(*)::int from agent_items where company_id = @CompanyId and agent = @Code and status = 'open'", new { c.CompanyId, Code });
        var msg = $"{due.Count} khách có khoản quá hạn, {waiting} khách nên nhắc." + (kept + justBroken.Count > 0 ? $" Lời hẹn đến ngày: {kept} khách giữ lời, {justBroken.Count} khách chưa trả đủ." : "");
        return new(due.Count, 0, waiting, 0, msg + (aiNote is null ? "" : $" Không dùng được AI: {aiNote}"));
    }

    /// <summary>Tiền khách trả theo lời hẹn p: từ ngày ghi lời hẹn đến ngày hẹn (không quá @today), bỏ phiếu thu đã bị huỷ. Trả sau ngày hẹn không tính là giữ lời; số còn nợ lấy từ công nợ, không lấy từ đây.</summary>
    internal const string PromiseReceived = """
        coalesce((select sum(e.credit) from ledger_entries e join vouchers v on v.id = e.voucher_id
                  where e.company_id = p.company_id and e.partner_id = p.partner_id and e.account like '131%' and e.contra_account like '11%'
                    and e.posting_date between (p.created_at at time zone 'Asia/Ho_Chi_Minh')::date and least(p.promised_date, @today::date) and v.reversal_of is null
                    and not exists(select 1 from vouchers r where r.reversal_of = v.id and r.status = 'posted' and r.posting_date <= @today::date)), 0)
        """;

    /// <summary>Lời hẹn đã quá ngày: so tiền thu của khách từ lúc hẹn đến ngày hẹn, đủ thì "kept", thiếu thì "broken". Trả đủ sớm cũng đóng. Khách vừa thất hẹn được báo ngay, không đợi hết số ngày giữa hai lần nhắc.</summary>
    private static async Task<(int Kept, HashSet<int> Broken)> SettlePromisesAsync(NpgsqlConnection conn, int companyId, DateTime today)
    {
        var kept = 0;
        var broken = new HashSet<int>();
        foreach (var p in (await conn.QueryAsync<(long Id, int Partner, DateTime Date, decimal Amount, decimal Received)>($"""
                     select p.id, p.partner_id, p.promised_date::timestamp, p.amount,
                            {PromiseReceived}
                     from debt_promises p where p.company_id = @companyId and p.status = 'open'
                     """, new { companyId, today })).ToList())
        {
            var status = p.Received >= p.Amount ? "kept" : p.Date < today ? "broken" : null;
            if (status is null) continue;
            await conn.ExecuteAsync("update debt_promises set status = @status, received = @Received, closed_at = now() where id = @Id", new { p.Id, status, p.Received });
            if (status == "kept") kept++;
            else broken.Add(p.Partner);
        }
        return (kept, broken);
    }

    // ---------------- Lời nhắn do AI viết ----------------
    private const string Prompt = """
        Bạn viết một đoạn ngắn (2–3 câu, tối đa 70 từ) bằng tiếng Việt cho thư nhắc thanh toán gửi khách hàng, đặt ngay sau câu chào và trước bảng hoá đơn quá hạn.
        Giọng lịch sự, tôn trọng, gọi khách là "Quý khách", xưng "chúng tôi". Không đe doạ, không nhắc kiện tụng hay phạt, không hứa giảm trừ. Chỉ nêu con số, ngày có trong "facts". Không viết câu chào, chữ ký, bảng số.
        Khuôn trả lời: {"note": "đoạn văn"}
        """;

    private static string FactText(DebtCollectRules.Facts f) => DebtCollectRules.Explain(f) + $" Tổng quá hạn {DebtSettlementEndpoints.Vnd(f.Overdue)}.";

    private async Task<(string? Note, bool Called, string? Why)> NoteAsync(NpgsqlConnection conn, AgentContext c, DebtCollectRules.Facts f, string key, int partnerId)
    {
        var facts = FactText(f);
        var old = await conn.QuerySingleOrDefaultAsync<(string? Note, string? Facts, bool Ai)>(
            "select payload->>'note', payload->>'facts', coalesce((payload->>'note_ai')::boolean, false) from agent_items where company_id = @CompanyId and agent = @Code and item_key = @key", new { c.CompanyId, Code, key });
        if (old.Ai && old.Facts == facts) return (old.Note, false, null);
        try
        {
            if (await ai.AskAsync(conn, c.CompanyId, c.RunAs, Prompt, new { customer = f.Name, facts }, c.Ct) is not { } a || !a.Json.TryGetProperty("note", out var n) || n.ValueKind != JsonValueKind.String) return (null, true, null);
            var text = AgentRules.Cut(a.Masker.Unmask(n.GetString()), 800);
            // Có con số không nằm trong dữ kiện, có lời doạ thì bỏ, dùng lời nhắn soạn sẵn.
            return (text.Length >= 20 && DebtCollectRules.NoteAllowed(text, facts) ? text : null, true, null);
        }
        catch (ErpException e) { return (null, true, e.Message); }
    }

    // ---------------- Duyệt ----------------
    private sealed record Input(string? Action, string? To, string? Subject, string? Note, bool? Attach, DateTime? Date, decimal? Amount);
    private static readonly JsonSerializerOptions InJson = new(JsonSerializerDefaults.Web) { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    public async Task<AgentDecision> ApproveAsync(AgentDecisionContext c)
    {
        var i = c.Input is { ValueKind: JsonValueKind.Object } j ? j.Deserialize<Input>(InJson) : null;
        var pid = c.Payload.GetProperty("partner_id").GetInt32();
        var today = TodoDigest.VnNow(DateTime.UtcNow).Date;
        await using var conn = await db.OpenAsync(c.Ct);
        switch (i?.Action)
        {
            case "send":
                if (!c.User.HasPerm(Perm.VoucherPost)) throw new ErpException("Bạn không có quyền gửi thư nhắc nợ.", 403);
                if (i.Note is { Length: > 2000 }) throw new ErpException("Lời nhắn tối đa 2.000 ký tự.");
                var m = await DebtReminderService.SendOneAsync(conn, c.CompanyId, pid, i.To, c.UserId, today, i.Attach ?? true, Account, c.Ct, i.Subject, i.Note);
                return new($"Đã gửi thư nhắc tới {m.To}.");
            case "promise":
                if (!c.User.HasPerm(Perm.VoucherEdit)) throw new ErpException("Bạn không có quyền ghi lời hẹn trả nợ.", 403);
                var d = await DebtPromiseEndpoints.AddAsync(conn, c.CompanyId, c.UserId, pid, i.Date, i.Amount, i.Note);
                return new($"Đã ghi: hẹn trả {DebtSettlementEndpoints.Vnd(i.Amount ?? 0)} ngày {d:dd'/'MM'/'yyyy}. Đến ngày agent tự kiểm tra.");
            case "call":
                if (!c.User.HasPerm(Perm.CrmEdit)) throw new ErpException("Bạn không có quyền tạo việc chăm sóc khách hàng.", 403);
                var name = await conn.ExecuteScalarAsync<string?>("select name from partners where id = @pid and company_id = @CompanyId", new { pid, c.CompanyId }) ?? throw new ErpException("Không tìm thấy khách hàng.", 404);
                var at = (i.Date ?? today).Date;
                if (at < today) throw new ErpException("Ngày gọi không được trước hôm nay.");
                // Hạn 17 giờ Việt Nam của ngày đã chọn.
                var id = await CrmEndpoints.SaveActivityAsync(conn, null, new(c.CompanyId, c.UserId, c.User.HasPerm(Perm.CrmAll)), null,
                    new(null, pid, "call", AgentRules.Cut($"Gọi nhắc nợ: {name}", 250), DateTime.SpecifyKind(at.AddHours(10), DateTimeKind.Utc), false, c.Payload.TryGetProperty("facts", out var ft) ? ft.GetString() : null));
                return new($"Đã tạo việc gọi điện ngày {at:dd'/'MM'/'yyyy} (việc số {id}).");
            default: throw new ErpException("Chọn gửi thư, ghi lời hẹn hoặc tạo việc gọi điện.");
        }
    }

    /// <summary>Số ngày khách thường trả chậm (bình quân theo số tiền, 12 tháng, từ ba lần đối trừ).</summary>
    internal static async Task<Dictionary<int, int>> UsualLateAsync(System.Data.IDbConnection conn, int companyId, string account, DateTime today)
        => (await conn.QueryAsync<(int Partner, int Days)>("""
            select s.partner_id, round(sum((v.posting_date - coalesce(i.due_date, oi.due_date)) * s.amount) / sum(s.amount))::int
            from debt_settlements s join vouchers v on v.id = s.payment_voucher_id and v.status = 'posted' left join vouchers i on i.id = s.invoice_voucher_id left join opening_invoices oi on oi.id = s.opening_invoice_id
            where s.company_id = @companyId and s.account like @account || '%' and coalesce(i.due_date, oi.due_date) is not null and v.posting_date > @from::date and s.amount > 0
            group by s.partner_id having count(*) >= 3
            """, new { companyId, account, from = today.AddYears(-1) })).ToDictionary(x => x.Partner, x => x.Days);
}

/// <summary>Lời hẹn trả nợ của khách (254).</summary>
public static class DebtPromiseEndpoints
{
    public sealed record PromiseInput(int PartnerId, DateTime? Date, decimal? Amount, string? Note);

    /// <summary>Ghi lời hẹn; lời hẹn đang chờ trước đó của khách được thay.</summary>
    internal static async Task<DateTime> AddAsync(NpgsqlConnection conn, int companyId, int userId, int partnerId, DateTime? date, decimal? amount, string? note)
    {
        var today = TodoDigest.VnNow(DateTime.UtcNow).Date;
        if (date is not { } d) throw new ErpException("Chưa chọn ngày hẹn trả.");
        if (d.Date < today || d.Date > today.AddYears(1)) throw new ErpException("Ngày hẹn trả từ hôm nay đến một năm tới.");
        if (amount is not > 0) throw new ErpException("Chưa nhập số tiền hẹn trả.");
        if (note is { Length: > 500 }) throw new ErpException("Ghi chú tối đa 500 ký tự.");
        await using var tx = await conn.BeginTransactionAsync();
        if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from partners where id = @partnerId and company_id = @companyId)", new { partnerId, companyId }, tx)) throw new ErpException("Khách hàng không thuộc đơn vị.", 404);
        await conn.ExecuteAsync("update debt_promises set status = 'cancelled', closed_at = now() where company_id = @companyId and partner_id = @partnerId and status = 'open'", new { companyId, partnerId }, tx);
        var id = await conn.ExecuteScalarAsync<long>("""
            insert into debt_promises(company_id, partner_id, promised_date, amount, note, created_by) values (@companyId, @partnerId, @d::date, @amount, @note, @userId) returning id
            """, new { companyId, partnerId, d = d.Date, amount, note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(), userId }, tx);
        await Audit.WriteAsync(conn, tx, companyId, userId, "create", "debt-promise", id, $"Khách {partnerId} hẹn trả {amount:0} ngày {d:dd'/'MM'/'yyyy}");
        await tx.CommitAsync();
        return d.Date;
    }

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/debt-promises").RequireAuthorization().CompanyScope();
        g.MapGet("", async (HttpContext ctx, Db db, int? partnerId) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select d.id, d.partner_id, p.code as partner_code, p.name as partner_name, d.promised_date, d.amount, d.note, d.status, d.received, d.created_at, d.closed_at, u.full_name as created_by_name
                from debt_promises d join partners p on p.id = d.partner_id left join users u on u.id = d.created_by
                where d.company_id = @companyId and (@partnerId::int is null or d.partner_id = @partnerId) order by (d.status = 'open') desc, d.promised_date desc, d.id desc limit 500
                """, new { companyId = ctx.CompanyId(), partnerId }));
        }).RequirePerm(Perm.ReportView);
        g.MapPost("", async (HttpContext ctx, Db db, PromiseInput i) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(new { date = await AddAsync(conn, ctx.CompanyId(), ctx.UserId(), i.PartnerId, i.Date, i.Amount, i.Note) });
        }).RequirePerm(Perm.VoucherEdit);
        g.MapPost("/{id:long}/cancel", async (HttpContext ctx, Db db, long id) =>
        {
            await using var conn = await db.OpenAsync();
            if (await conn.ExecuteAsync("update debt_promises set status = 'cancelled', closed_at = now() where id = @id and company_id = @companyId and status = 'open'", new { id, companyId = ctx.CompanyId() }) == 0)
                throw new ErpException("Không tìm thấy lời hẹn đang chờ.", 404);
            await Audit.WriteAsync(conn, null, ctx.CompanyId(), ctx.UserId(), "cancel", "debt-promise", id);
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);
    }
}
