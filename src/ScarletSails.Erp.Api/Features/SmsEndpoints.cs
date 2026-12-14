using System.Data;
using System.Globalization;
using Dapper;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record SmsSettingsInput(bool Enabled, string? Provider, string? Endpoint, string? TokenEnv, string? AuthHeader, string? AuthScheme, string? Sender,
    string? PhoneFormat, string? BodyTemplate, string? ZnsDebtTemplate, int SendFromHour, int SendToHour, int DailyLimit, bool RemindDebt, int RemindDebtDays, string? DebtText);

public sealed record SmsTestInput(string? Phone, string? Text);

/// <summary>Kênh SMS / Zalo ZNS (206): cấu hình theo đơn vị (quản trị), gửi thử, nhật ký gửi; nhắc nợ quá hạn qua tin nhắn chạy trong lượt nhắc nợ.</summary>
public static class SmsEndpoints
{
    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/sms").RequireAuthorization().CompanyScope().RequirePerm(Perm.SysAdmin);

        g.MapGet("/settings", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var s = await SmsSender.SettingsAsync(conn, ctx.CompanyId()) ?? new SmsSettings { CompanyId = ctx.CompanyId() };
            return Results.Ok(new
            {
                settings = s, token_found = !string.IsNullOrWhiteSpace(s.TokenEnv) && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(s.TokenEnv)),
                problems = s.Enabled ? SmsSender.Problems(s) : [], default_body = SmsSender.DefaultBody, default_debt_text = SmsSender.DefaultDebtText,
                default_zns_endpoint = SmsSender.DefaultZnsEndpoint,
                debt_placeholders = new[] { "company", "partner", "count", "amount", "max_days" },
                zns_params = new[] { "customer_name", "company_name", "invoice_count", "debt_amount", "max_days" },
            });
        });

        g.MapPut("/settings", async (HttpContext ctx, Db db, SmsSettingsInput i) =>
        {
            var s = new SmsSettings
            {
                CompanyId = ctx.CompanyId(), Enabled = i.Enabled, Provider = i.Provider is "http" or "zalo_zns" ? i.Provider : throw new ErpException("Chọn nhà cung cấp tin nhắn."),
                Endpoint = Trim(i.Endpoint, 500), TokenEnv = Trim(i.TokenEnv, 100), AuthHeader = Trim(i.AuthHeader, 60) ?? "Authorization", AuthScheme = Trim(i.AuthScheme, 20) ?? "",
                Sender = Trim(i.Sender, 30), PhoneFormat = i.PhoneFormat == "0" ? "0" : "84", BodyTemplate = Trim(i.BodyTemplate, 4000), ZnsDebtTemplate = Trim(i.ZnsDebtTemplate, 40),
                SendFromHour = i.SendFromHour, SendToHour = i.SendToHour, DailyLimit = i.DailyLimit, RemindDebt = i.RemindDebt, RemindDebtDays = i.RemindDebtDays,
                DebtText = Trim(i.DebtText, 480),
            };
            if (s.SendFromHour is < 0 or > 23 || s.SendToHour is < 1 or > 24 || s.SendFromHour >= s.SendToHour) throw new ErpException("Khung giờ gửi không hợp lệ (từ giờ phải trước đến giờ).");
            if (s.DailyLimit is < 1 or > 100000) throw new ErpException("Giới hạn tin mỗi ngày từ 1 đến 100.000.");
            if (s.RemindDebtDays is < 1 or > 90) throw new ErpException("Nhắc lại sau từ 1 đến 90 ngày.");
            // Cấu hình tắt vẫn được lưu nháp; bật thì phải đủ.
            var problems = SmsSender.Problems(s);
            if (s.Enabled && problems.Count > 0) throw new ErpException(string.Join(" ", problems));
            if (!s.Enabled && problems.FirstOrDefault(p => p.Contains("biến môi trường chứa token chỉ") || p.Contains("http / https") || p.Contains("tiêu đề xác thực")) is { } hard)
                throw new ErpException(hard);
            await using var conn = await db.OpenAsync();
            await conn.ExecuteAsync("""
                insert into sms_settings(company_id, enabled, provider, endpoint, token_env, auth_header, auth_scheme, sender, phone_format, body_template, zns_debt_template,
                    send_from_hour, send_to_hour, daily_limit, remind_debt, remind_debt_days, debt_text)
                values (@CompanyId, @Enabled, @Provider, @Endpoint, @TokenEnv, @AuthHeader, @AuthScheme, @Sender, @PhoneFormat, @BodyTemplate, @ZnsDebtTemplate,
                    @SendFromHour, @SendToHour, @DailyLimit, @RemindDebt, @RemindDebtDays, @DebtText)
                on conflict (company_id) do update set enabled = excluded.enabled, provider = excluded.provider, endpoint = excluded.endpoint, token_env = excluded.token_env,
                    auth_header = excluded.auth_header, auth_scheme = excluded.auth_scheme, sender = excluded.sender, phone_format = excluded.phone_format,
                    body_template = excluded.body_template, zns_debt_template = excluded.zns_debt_template, send_from_hour = excluded.send_from_hour,
                    send_to_hour = excluded.send_to_hour, daily_limit = excluded.daily_limit, remind_debt = excluded.remind_debt, remind_debt_days = excluded.remind_debt_days,
                    debt_text = excluded.debt_text, updated_at = now()
                """, s);
            return Results.Ok(new { ok = true });
        });

        // Gửi thử: SMS = nội dung nhập; Zalo ZNS = mẫu nhắc nợ với số liệu mẫu (ZNS chỉ gửi theo mẫu đã duyệt). Không áp khung giờ.
        g.MapPost("/test", async (HttpContext ctx, Db db, SmsTestInput i) =>
        {
            await using var conn = await db.OpenAsync();
            var s = await SmsSender.SettingsAsync(conn, ctx.CompanyId()) ?? throw new ErpException("Chưa cấu hình kênh tin nhắn.");
            if (!s.Enabled) throw new ErpException("Chưa bật kênh tin nhắn.");
            if (SmsSender.NormalizePhone(i.Phone) is null) throw new ErpException("Số điện thoại không hợp lệ (số di động Việt Nam 10 chữ số).");
            var company = await conn.ExecuteScalarAsync<string>("select name from companies where id = @id", new { id = ctx.CompanyId() });
            var text = string.IsNullOrWhiteSpace(i.Text) ? $"{company}: tin nhan thu tu phan mem ke toan." : i.Text.Trim();
            if (text.Length > 480) throw new ErpException("Nội dung tối đa 480 ký tự.");
            var data = new Dictionary<string, string> { ["customer_name"] = "Khach hang mau", ["company_name"] = company, ["invoice_count"] = "1", ["debt_amount"] = "1.000.000", ["max_days"] = "1" };
            var r = await SmsSender.SendAsync(conn, s, "test", i.Phone, text, data, s.ZnsDebtTemplate, null, ctx.UserId());
            return Results.Ok(r);
        });

        g.MapGet("/log", async (HttpContext ctx, Db db, string? status, string? kind) =>
        {
            await using var conn = await db.OpenAsync();
            var rows = await conn.QueryAsync("""
                select l.id, l.kind, l.provider, l.to_phone, p.code as partner_code, p.name as partner_name, l.body, l.status, l.provider_ref, l.error, u.full_name as created_by, l.at
                from sms_log l left join partners p on p.id = l.partner_id left join users u on u.id = l.created_by
                where l.company_id = @companyId and (@status::text is null or l.status = @status) and (@kind::text is null or l.kind = @kind)
                order by l.id desc limit 500
                """, new { companyId = ctx.CompanyId(), status = string.IsNullOrWhiteSpace(status) ? null : status, kind = string.IsNullOrWhiteSpace(kind) ? null : kind });
            return Results.Ok(rows);
        });
    }

    private static string? Trim(string? s, int n) => string.IsNullOrWhiteSpace(s) ? null : s.Trim().Length > n ? s.Trim()[..n] : s.Trim();

    /// <summary>
    /// Nhắc nợ quá hạn qua tin nhắn (TK 131): đơn vị bật kênh + bật nhắc nợ tin nhắn, trong khung giờ gửi; khách có số di động hợp lệ, có hoá đơn quá hạn,
    /// chưa được nhắn trong remind_debt_days ngày. Trả số tin đã gửi.
    /// </summary>
    public static async Task<int> RunDebtAsync(IDbConnection conn, int? onlyCompany, DateTime today, DateTime vnNow, ILogger log, CancellationToken ct)
    {
        var companies = (await conn.QueryAsync<int>("select company_id from sms_settings where enabled and remind_debt and (@onlyCompany::int is null or company_id = @onlyCompany)",
            new { onlyCompany })).ToList();
        var sent = 0;
        foreach (var cid in companies)
        {
            var s = (await SmsSender.SettingsAsync(conn, cid))!;
            if (!SmsSender.InWindow(s, vnNow)) continue;
            var company = await conn.ExecuteScalarAsync<string>("select name from companies where id = @cid", new { cid });
            var report = await DebtEndpoints.AgingAsync(conn, cid, DebtReminderService.Account, today, null);
            var recent = (await conn.QueryAsync<int>("""
                select distinct partner_id from sms_log where company_id = @cid and kind = 'debt' and status = 'sent' and partner_id is not null
                  and at > now() - make_interval(days => @days)
                """, new { cid, days = s.RemindDebtDays })).ToHashSet();
            var phones = (await conn.QueryAsync<(int Id, string? Phone)>("select id, phone from partners where company_id = @cid and phone is not null", new { cid }))
                .ToDictionary(x => x.Id, x => x.Phone);
            foreach (var p in report.Partners.Where(p => p.Docs.Any(d => d.DaysOverdue > 0) && !recent.Contains(p.PartnerId)))
            {
                ct.ThrowIfCancellationRequested();
                if (SmsSender.NormalizePhone(phones.GetValueOrDefault(p.PartnerId)) is null) continue;
                var overdue = p.Docs.Where(d => d.DaysOverdue > 0).ToList();
                var amount = overdue.Sum(d => d.Remaining).ToString("#,0", Vi);
                var values = new Dictionary<string, string>
                {
                    ["company"] = company, ["partner"] = p.PartnerName, ["count"] = overdue.Count.ToString(), ["amount"] = amount,
                    ["max_days"] = overdue.Max(d => d.DaysOverdue).ToString(),
                };
                var text = SmsSender.Fill(s.DebtText ?? SmsSender.DefaultDebtText, values, false);
                var data = new Dictionary<string, string>
                {
                    ["customer_name"] = p.PartnerName, ["company_name"] = company, ["invoice_count"] = values["count"], ["debt_amount"] = amount, ["max_days"] = values["max_days"],
                };
                var r = await SmsSender.SendAsync(conn, s, "debt", phones[p.PartnerId], text, data, s.ZnsDebtTemplate, p.PartnerId, null, ct);
                if (r.Status == "sent") sent++;
                else log.LogWarning("Nhắc nợ tin nhắn đơn vị {Company} đối tượng {Partner}: {Status} {Error}", cid, p.PartnerCode, r.Status, r.Error);
                if (r.Error?.StartsWith("Đã đạt giới hạn", StringComparison.Ordinal) == true) break;
            }
        }
        return sent;
    }
}
