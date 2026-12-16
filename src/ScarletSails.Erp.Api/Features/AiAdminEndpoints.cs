using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record AiSettingsInput(bool Enabled, long DefaultMonthlyTokens);
/// <summary>ApiKey null / rỗng = giữ khoá đã lưu; ClearKey = xoá khoá đã lưu.</summary>
public sealed record AiProviderInput(string Kind, string Model, string? Endpoint, string? ApiKey, bool ClearKey, string? Effort, int MaxOutputTokens,
    bool IsActive, string? Note);
public sealed record AiQuotaInput(long? MonthlyTokens, bool Enabled);
/// <param name="AiAgent">null = giữ nguyên quyền trợ lý lập chứng từ (218).</param>
public sealed record AiRoleInput(bool AiUse, bool AiInsights, bool AiAdmin, bool? AiAgent = null);
public sealed record AiPrivacyInput(bool MaskEmail, bool MaskPhone, bool MaskIdNumber, bool MaskBankAccount, bool MaskTaxCode, bool MaskPartnerName,
    string[]? BlockedKeywords);
public sealed record AiPrivacyPreviewInput(string Text, int? CompanyId);

/// <summary>Quản trị AI (183): bật / tắt, hạn mức mặc định, nhà cung cấp theo đơn vị + kiểm tra kết nối, hạn mức từng người, quyền AI theo vai trò, thống kê, nhật ký.</summary>
public static class AiAdminEndpoints
{
    private const int MaxRows = 5000;

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/admin/ai").RequireAuthorization().RequirePerm(Perm.AiAdmin);

        g.MapGet("/settings", async (Db db) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QuerySingleAsync("select enabled, default_monthly_tokens from ai_settings where id = 1"));
        });

        g.MapPut("/settings", async (HttpContext ctx, Db db, AiSettingsInput i) =>
        {
            var errs = AiRules.ValidateQuota(i.DefaultMonthlyTokens);
            if (errs.Count > 0) throw new ErpException(string.Join(" ", errs));
            await using var conn = await db.OpenAsync();
            await conn.ExecuteAsync("update ai_settings set enabled = @Enabled, default_monthly_tokens = @DefaultMonthlyTokens, updated_at = now(), updated_by = @by where id = 1",
                new { i.Enabled, i.DefaultMonthlyTokens, by = ctx.UserId() });
            await Audit.WriteAsync(conn, null, null, ctx.UserId(), "update", "ai_settings", 1, $"bật {i.Enabled}, hạn mức mặc định {i.DefaultMonthlyTokens:N0}");
            return Results.Ok();
        });

        g.MapGet("/presets", () => Results.Ok(AiRules.Presets.Select(p => new { p.Code, p.Name, p.Kind, p.Endpoint, p.Model, p.Local, p.Note })));

        // Nhà cung cấp: mặc định hệ thống (company_id null) + riêng từng đơn vị; mỗi đơn vị kèm nhà cung cấp thực dùng.
        g.MapGet("/providers", async (Db db, AiGateway gw, AssistantOptions opt) =>
        {
            await using var conn = await db.OpenAsync();
            var rows = (await conn.QueryAsync("""
                select p.id, p.company_id, c.code as company_code, c.name as company_name, p.kind, p.model, p.endpoint, p.api_key_enc, p.effort,
                       p.max_output_tokens, p.is_active, p.note, p.updated_at, u.username as updated_by_name
                from ai_providers p left join companies c on c.id = p.company_id left join users u on u.id = p.updated_by
                order by p.company_id nulls first, c.code
                """)).Select(r =>
            {
                string? masked;
                try { masked = AiRules.MaskKey(gw.Unprotect((string?)r.api_key_enc)); }
                catch (ErpException) { masked = "(không đọc được — nhập lại)"; }
                return new
                {
                    id = (int)r.id, company_id = (int?)r.company_id, company_code = (string?)r.company_code, company_name = (string?)r.company_name,
                    kind = (string)r.kind, kind_label = AiRules.KindLabels[(string)r.kind], model = (string)r.model, endpoint = (string?)r.endpoint,
                    has_key = r.api_key_enc is not null, key_masked = masked, effort = (string?)r.effort, max_output_tokens = (int)r.max_output_tokens,
                    is_active = (bool)r.is_active, note = (string?)r.note, updated_at = (DateTime)r.updated_at, updated_by_name = (string?)r.updated_by_name,
                    local = AiRules.IsLocalEndpoint((string?)r.endpoint),
                };
            }).ToList();
            var companies = new List<object>();
            foreach (var c in await conn.QueryAsync<(int Id, string Code, string Name)>("select id, code, name from companies where is_active order by code"))
            {
                var e = await gw.ResolveAsync(conn, c.Id, withKey: false);
                companies.Add(new { id = c.Id, code = c.Code, name = c.Name, source = e.Source, kind = e.Kind, kind_label = AiRules.KindLabels[e.Kind], model = e.Model });
            }
            return Results.Ok(new { server = new { claude_key = gw.ServerClaudeKey, model = opt.Model, enabled = opt.Enabled }, rows, companies });
        });

        // scope: 0 = mặc định hệ thống, khác 0 = mã đơn vị.
        g.MapPut("/providers/{scope:int}", async (HttpContext ctx, Db db, AiGateway gw, int scope, AiProviderInput i) =>
        {
            await using var conn = await db.OpenAsync();
            int? companyId = scope == 0 ? null : scope;
            if (companyId is int cid && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from companies where id = @cid)", new { cid }))
                throw new ErpException("Đơn vị không tồn tại.", 404);
            var stored = await conn.ExecuteScalarAsync<string?>("select api_key_enc from ai_providers where coalesce(company_id, 0) = @scope", new { scope });
            var newKey = string.IsNullOrWhiteSpace(i.ApiKey) ? null : i.ApiKey.Trim();
            if (newKey is { Length: > 500 }) throw new ErpException("Khoá quá dài.");
            var effort = string.IsNullOrWhiteSpace(i.Effort) ? null : i.Effort.Trim();
            var endpoint = string.IsNullOrWhiteSpace(i.Endpoint) ? null : i.Endpoint.Trim();
            var kind = (i.Kind ?? "").Trim();
            var errs = AiRules.ValidateProvider(kind, i.Model, endpoint, effort, i.MaxOutputTokens, newKey is not null || (stored is not null && !i.ClearKey));
            if (i.Note is { Length: > 300 }) errs.Add("Ghi chú tối đa 300 ký tự.");
            if (errs.Count > 0) throw new ErpException(string.Join(" ", errs));
            var enc = newKey is not null ? gw.Protect(newKey) : i.ClearKey ? null : stored;
            var p = new { companyId, kind, model = i.Model.Trim(), endpoint, enc, effort, i.MaxOutputTokens, i.IsActive, note = string.IsNullOrWhiteSpace(i.Note) ? null : i.Note.Trim(), by = ctx.UserId(), scope };
            var n = await conn.ExecuteAsync("""
                update ai_providers set kind = @kind, model = @model, endpoint = @endpoint, api_key_enc = @enc, effort = @effort, max_output_tokens = @MaxOutputTokens,
                    is_active = @IsActive, note = @note, updated_at = now(), updated_by = @by
                where coalesce(company_id, 0) = @scope
                """, p);
            if (n == 0)
                await conn.ExecuteAsync("""
                    insert into ai_providers(company_id, kind, model, endpoint, api_key_enc, effort, max_output_tokens, is_active, note, updated_by)
                    values (@companyId, @kind, @model, @endpoint, @enc, @effort, @MaxOutputTokens, @IsActive, @note, @by)
                    """, p);
            // Không ghi khoá vào nhật ký — chỉ ghi có đổi khoá hay không.
            await Audit.WriteAsync(conn, null, null, ctx.UserId(), "update", "ai_provider", scope,
                $"{(companyId is null ? "mặc định hệ thống" : $"đơn vị {companyId}")}: {kind} {p.model} {endpoint ?? ""} — khoá {(newKey is not null ? "đổi" : i.ClearKey ? "xoá" : "giữ")}, dùng {i.IsActive}");
            return Results.Ok();
        });

        g.MapDelete("/providers/{scope:int}", async (HttpContext ctx, Db db, int scope) =>
        {
            await using var conn = await db.OpenAsync();
            var n = await conn.ExecuteAsync("delete from ai_providers where coalesce(company_id, 0) = @scope", new { scope });
            if (n == 0) throw new ErpException("Chưa có cấu hình để xoá.", 404);
            await Audit.WriteAsync(conn, null, null, ctx.UserId(), "delete", "ai_provider", scope);
            return Results.Ok();
        });

        // Kiểm tra kết nối của nhà cung cấp thực dùng cho phạm vi (0 = mặc định hệ thống / cấu hình máy chủ).
        g.MapPost("/providers/{scope:int}/test", async (HttpContext ctx, Db db, AiGateway gw, int scope) =>
        {
            await using var conn = await db.OpenAsync();
            int? companyId = scope == 0 ? null : scope;
            var c = await gw.ResolveAsync(conn, companyId);
            if (!gw.Ready(c, !string.IsNullOrEmpty(c.ApiKey)))
                return Results.Ok(new { ok = false, message = "Chưa có khoá: nhập khoá API hoặc đặt khoá Claude cho máy chủ.", source = c.Source, model = c.Model });
            try
            {
                var (text, inTok, outTok, ms) = await gw.TestAsync(c, ctx.RequestAborted);
                await AiGateway.LogAsync(conn, companyId, ctx.UserId(), "test", c, "ok", inTok, outTok, null, ms);
                return Results.Ok(new { ok = true, message = $"Kết nối được ({ms:N0} ms). Mô hình trả lời: {text}", source = c.Source, model = c.Model, ms });
            }
            catch (AiCallException e)
            {
                await AiGateway.LogAsync(conn, companyId, ctx.UserId(), "test", c, "error", 0, 0, e.Message, 0);
                return Results.Ok(new { ok = false, message = e.Message, source = c.Source, model = c.Model });
            }
        });

        // Hạn mức từng người dùng (tháng hiện tại).
        g.MapGet("/quotas", async (Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var def = await conn.ExecuteScalarAsync<long>("select default_monthly_tokens from ai_settings where id = 1");
            var rows = await conn.QueryAsync("""
                select u.id, u.username, u.full_name, u.is_active, u.is_admin, r.name as role_name, coalesce(r.permissions, '{}') as permissions,
                       q.monthly_tokens, coalesce(q.enabled, true) as enabled,
                       coalesce((select sum(a.input_tokens + a.output_tokens) from ai_usage a where a.user_id = u.id and a.at >= date_trunc('month', now())), 0) as used,
                       (select max(a.at) from ai_usage a where a.user_id = u.id and a.status = 'ok') as last_used_at
                from users u left join roles r on r.id = u.role_id left join ai_user_quotas q on q.user_id = u.id order by u.username
                """);
            return Results.Ok(rows.Select(r =>
            {
                var perms = (string[])r.permissions;
                var limit = AiRules.EffectiveLimit((long?)r.monthly_tokens, def);
                var used = (long)r.used;
                return new
                {
                    id = (int)r.id, username = (string)r.username, full_name = (string)r.full_name, is_active = (bool)r.is_active, role_name = (string?)r.role_name,
                    has_ai = (bool)r.is_admin || perms.Contains(Perm.AiUse) || perms.Contains(Perm.AiInsights),
                    monthly_tokens = (long?)r.monthly_tokens, limit, used, enabled = (bool)r.enabled, last_used_at = (DateTime?)r.last_used_at,
                    percent = limit > 0 ? Math.Round(used * 100m / limit, 1) : (decimal?)null,
                };
            }));
        });

        g.MapPut("/quotas/{userId:int}", async (HttpContext ctx, Db db, int userId, AiQuotaInput i) =>
        {
            var errs = AiRules.ValidateQuota(i.MonthlyTokens);
            if (errs.Count > 0) throw new ErpException(string.Join(" ", errs));
            await using var conn = await db.OpenAsync();
            if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from users where id = @userId)", new { userId })) throw new ErpException("Người dùng không tồn tại.", 404);
            await conn.ExecuteAsync("""
                insert into ai_user_quotas(user_id, monthly_tokens, enabled, updated_by) values (@userId, @MonthlyTokens, @Enabled, @by)
                on conflict (user_id) do update set monthly_tokens = excluded.monthly_tokens, enabled = excluded.enabled, updated_at = now(), updated_by = excluded.updated_by
                """, new { userId, i.MonthlyTokens, i.Enabled, by = ctx.UserId() });
            await Audit.WriteAsync(conn, null, null, ctx.UserId(), "update", "ai_quota", userId,
                $"hạn mức {(i.MonthlyTokens is long m ? m.ToString("N0") : "theo mặc định")}, dùng {i.Enabled}");
            return Results.Ok();
        });

        // Quyền AI theo vai trò (ghi vào roles.permissions — có hiệu lực khi người dùng đăng nhập lại).
        g.MapGet("/roles", async (Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var rows = await conn.QueryAsync<(int Id, string Code, string Name, string[] Permissions, int Users)>("""
                select r.id, r.code, r.name, r.permissions, (select count(*)::int from users u where u.role_id = r.id and u.is_active) from roles r order by r.code
                """);
            return Results.Ok(rows.Select(r => new
            {
                id = r.Id, code = r.Code, name = r.Name, users = r.Users,
                ai_use = r.Permissions.Contains(Perm.AiUse), ai_insights = r.Permissions.Contains(Perm.AiInsights), ai_admin = r.Permissions.Contains(Perm.AiAdmin),
                ai_agent = r.Permissions.Contains(Perm.AiAgent), voucher_edit = r.Permissions.Contains(Perm.VoucherEdit),
                cat_edit = r.Permissions.Contains(Perm.CatEdit), crm_edit = r.Permissions.Contains(Perm.CrmEdit),
            }));
        });

        g.MapPut("/roles/{id:int}", async (HttpContext ctx, Db db, SessionGuard guard, int id, AiRoleInput i) =>
        {
            await using var conn = await db.OpenAsync();
            var perms = await conn.ExecuteScalarAsync<string[]?>("select permissions from roles where id = @id", new { id }) ?? throw new ErpException("Vai trò không tồn tại.", 404);
            var agent = i.AiAgent ?? perms.Contains(Perm.AiAgent);
            var set = perms.Where(p => p is not (Perm.AiUse or Perm.AiInsights or Perm.AiAdmin or Perm.AiAgent)).ToList();
            if (i.AiUse) set.Add(Perm.AiUse);
            if (i.AiInsights) set.Add(Perm.AiInsights);
            if (i.AiAdmin) set.Add(Perm.AiAdmin);
            if (agent) set.Add(Perm.AiAgent);
            await conn.ExecuteAsync("update roles set permissions = @set where id = @id", new { set = set.ToArray(), id });
            guard.InvalidateAll();
            await Audit.WriteAsync(conn, null, null, ctx.UserId(), "update", "role", id, $"AI: hỏi đáp {i.AiUse}, nhận xét {i.AiInsights}, quản trị {i.AiAdmin}, lập chứng từ {agent}");
            return Results.Ok();
        });

        // Thống kê sử dụng trong khoảng ngày.
        g.MapGet("/summary", async (Db db, DateTime from, DateTime to) =>
        {
            if (to < from) throw new ErpException("Đến ngày phải sau từ ngày.");
            if ((to - from).TotalDays > 366) throw new ErpException("Khoảng thống kê tối đa 1 năm.");
            await using var conn = await db.OpenAsync();
            var p = new { from = from.Date, to = to.Date };
            const string W = "a.at >= @from::date and a.at < (@to::date + 1)";
            var k = await conn.QuerySingleAsync($"""
                select count(*) filter (where a.feature <> 'test') as requests, count(*) filter (where a.status = 'ok' and a.feature <> 'test') as ok,
                       count(*) filter (where a.status = 'error') as errors, count(*) filter (where a.status in ('quota', 'disabled', 'blocked')) as blocked,
                       coalesce(sum(a.input_tokens), 0) as input_tokens, coalesce(sum(a.output_tokens), 0) as output_tokens,
                       count(distinct a.user_id) filter (where a.status = 'ok' and a.feature <> 'test') as users
                from ai_usage a where {W}
                """, p);
            var byDay = await conn.QueryAsync($"""
                select (a.at at time zone current_setting('TimeZone'))::date as day, count(*) as requests, coalesce(sum(a.input_tokens + a.output_tokens), 0) as tokens
                from ai_usage a where {W} group by 1 order by 1
                """, p);
            var byFeature = (await conn.QueryAsync<(string Feature, long Requests, long Tokens)>($"""
                select a.feature, count(*), coalesce(sum(a.input_tokens + a.output_tokens), 0) from ai_usage a where {W} group by 1 order by 3 desc
                """, p)).Select(r => new { feature = r.Feature, label = AiRules.FeatureLabels.GetValueOrDefault(r.Feature, r.Feature), requests = r.Requests, tokens = r.Tokens });
            var byUser = await conn.QueryAsync($"""
                select a.user_id, u.username, u.full_name, count(*) as requests, coalesce(sum(a.input_tokens + a.output_tokens), 0) as tokens
                from ai_usage a left join users u on u.id = a.user_id where {W} group by 1, 2, 3 order by 5 desc limit 10
                """, p);
            var byCompany = await conn.QueryAsync($"""
                select a.company_id, c.code, c.name, count(*) as requests, coalesce(sum(a.input_tokens + a.output_tokens), 0) as tokens
                from ai_usage a left join companies c on c.id = a.company_id where {W} group by 1, 2, 3 order by 5 desc
                """, p);
            var byModel = await conn.QueryAsync($"""
                select a.provider_kind, a.model, count(*) as requests, coalesce(sum(a.input_tokens), 0) as input_tokens, coalesce(sum(a.output_tokens), 0) as output_tokens
                from ai_usage a where {W} and a.model is not null group by 1, 2 order by 4 + 5 desc
                """, p);
            return Results.Ok(new { kpi = k, by_day = byDay, by_feature = byFeature, by_user = byUser, by_company = byCompany, by_model = byModel });
        });

        g.MapGet("/usage", async (HttpContext ctx, Db db, DateTime from, DateTime to, int? userId, string? status) =>
        {
            if (to < from) throw new ErpException("Đến ngày phải sau từ ngày.");
            await using var conn = await db.OpenAsync();
            var rows = (await conn.QueryAsync($"""
                select a.id, a.at, a.company_id, c.code as company_code, a.user_id, u.username, u.full_name, a.feature, a.provider_kind, a.provider_source, a.model,
                       a.input_tokens, a.output_tokens, a.status, a.error, a.duration_ms, a.conversation_id, a.masked
                from ai_usage a left join users u on u.id = a.user_id left join companies c on c.id = a.company_id
                where a.at >= @from::date and a.at < (@to::date + 1) and (@userId::int is null or a.user_id = @userId) and (@status::text is null or a.status = @status)
                order by a.at desc limit {MaxRows}
                """, new { from = from.Date, to = to.Date, userId, status = string.IsNullOrWhiteSpace(status) ? null : status })).Select(r => new
            {
                id = (long)r.id, at = (DateTime)r.at, company_id = (int?)r.company_id, company_code = (string?)r.company_code, user_id = (int?)r.user_id,
                username = (string?)r.username, full_name = (string?)r.full_name, feature = (string)r.feature,
                feature_label = AiRules.FeatureLabels.GetValueOrDefault((string)r.feature, (string)r.feature),
                provider = r.provider_kind is null ? null : AiRules.KindLabels.GetValueOrDefault((string)r.provider_kind, (string)r.provider_kind),
                provider_source = (string?)r.provider_source, model = (string?)r.model, input_tokens = (long)r.input_tokens, output_tokens = (long)r.output_tokens,
                status = (string)r.status, status_label = AiRules.StatusLabels.GetValueOrDefault((string)r.status, (string)r.status), error = (string?)r.error,
                duration_ms = (int?)r.duration_ms, conversation_id = (long?)r.conversation_id, masked = (int)r.masked,
            }).ToList();
            return RowLimit.Ok(ctx, rows, MaxRows);
        });

        // ---------------- Bảo vệ dữ liệu (185) ----------------
        g.MapGet("/privacy", async (Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var p = await AiGateway.PrivacyAsync(conn);
            return Results.Ok(new
            {
                mask_email = p.MaskEmail, mask_phone = p.MaskPhone, mask_id_number = p.MaskIdNumber, mask_bank_account = p.MaskBankAccount,
                mask_tax_code = p.MaskTaxCode, mask_partner_name = p.MaskPartnerName, blocked_keywords = p.BlockedKeywords,
                tools = AssistantTools.All.Select(t => new
                {
                    name = t.Name, description = t.Description, perm = AssistantTools.PermOf(t.Name),
                    perm_label = AssistantTools.PermOf(t.Name) is var tp && tp.StartsWith(ReportGate.ReportPermPrefix, StringComparison.Ordinal)
                        ? "Xem báo cáo: " + (ReportCatalog.Find(tp[ReportGate.ReportPermPrefix.Length..])?.Name ?? tp)
                        : SystemEndpoints.PermissionLabels.GetValueOrDefault(tp, tp),
                }),
            });
        });

        g.MapPut("/privacy", async (HttpContext ctx, Db db, AiPrivacyInput i) =>
        {
            var errs = AiMasker.ValidateKeywords(i.BlockedKeywords, out var keywords);
            if (errs.Count > 0) throw new ErpException(string.Join(" ", errs));
            await using var conn = await db.OpenAsync();
            await conn.ExecuteAsync("""
                update ai_privacy set mask_email = @MaskEmail, mask_phone = @MaskPhone, mask_id_number = @MaskIdNumber, mask_bank_account = @MaskBankAccount,
                    mask_tax_code = @MaskTaxCode, mask_partner_name = @MaskPartnerName, blocked_keywords = @keywords, updated_at = now(), updated_by = @by
                where id = 1
                """, new { i.MaskEmail, i.MaskPhone, i.MaskIdNumber, i.MaskBankAccount, i.MaskTaxCode, i.MaskPartnerName, keywords, by = ctx.UserId() });
            var on = new List<string>();
            if (i.MaskEmail) on.Add("email");
            if (i.MaskPhone) on.Add("điện thoại");
            if (i.MaskIdNumber) on.Add("CCCD/CMND");
            if (i.MaskBankAccount) on.Add("số tài khoản");
            if (i.MaskTaxCode) on.Add("MST");
            if (i.MaskPartnerName) on.Add("tên đối tượng");
            await Audit.WriteAsync(conn, null, null, ctx.UserId(), "update", "ai_privacy", 1,
                $"che: {(on.Count > 0 ? string.Join(", ", on) : "không")}; {keywords.Length} từ khoá chặn");
            return Results.Ok();
        });

        // Thử che một đoạn chữ với cài đặt đang lưu (tên đối tượng theo đơn vị chọn) — không gọi AI.
        g.MapPost("/privacy/preview", async (Db db, AiPrivacyPreviewInput i) =>
        {
            await using var conn = await db.OpenAsync();
            var p = await AiGateway.PrivacyAsync(conn);
            var m = await AiGateway.MaskerAsync(conn, i.CompanyId ?? 0, p);
            var text = (i.Text ?? "").Length > 5000 ? i.Text![..5000] : i.Text ?? "";
            var masked = m.MaskText(text);
            return Results.Ok(new { masked, count = m.Count, blocked = AiMasker.BlockedKeyword(text, p.BlockedKeywords) });
        });

        AiKnowledgeEndpoints.Map(g);
        AssistantAgent.MapAdmin(g);
    }
}
