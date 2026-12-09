using System.Globalization;
using System.Text;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record MailSettingsInput(bool Enabled, string? Host, int Port, bool UseTls, string? Username, string? PasswordEnv,
    string? FromAddress, string? FromName, bool RemindOverdue, bool RemindDebt = false, int RemindDebtDays = 7, bool NotifyRecurring = true,
    bool TodoDigest = true, int TodoDigestHour = 7, bool RemindAdvance = false, int RemindAdvanceDays = 7, bool RemindOther = false,
    bool RemindPrepay = false, int RemindPrepayDays = 7);
public sealed record MailTestInput(string To);

/// <summary>Cấu hình thư điện tử của đơn vị, gửi thử, nhật ký gửi.</summary>
public static class MailEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/mail").RequireAuthorization().CompanyScope().RequirePerm(Perm.SysAdmin);

        g.MapGet("/settings", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var s = await Mailer.LoadAsync(conn, ctx.CompanyId()) ?? new MailSettings(false, null, 587, true, null, null, null, null, true);
            return Results.Ok(new
            {
                enabled = s.Enabled, host = s.Host, port = s.Port, use_tls = s.UseTls, username = s.Username, password_env = s.PasswordEnv,
                from_address = s.FromAddress, from_name = s.FromName, remind_overdue = s.RemindOverdue,
                remind_debt = s.RemindDebt, remind_debt_days = s.RemindDebtDays, notify_recurring = s.NotifyRecurring,
                todo_digest = s.TodoDigest, todo_digest_hour = s.TodoDigestHour,
                remind_advance = s.RemindAdvance, remind_advance_days = s.RemindAdvanceDays,
                remind_other = s.RemindOther, remind_prepay = s.RemindPrepay, remind_prepay_days = s.RemindPrepayDays,
                todo_digest_last = await conn.ExecuteScalarAsync<DateTime?>(
                    "select max(run_date)::timestamp from todo_digest_runs where company_id = @c", new { c = ctx.CompanyId() }),
                password_found = !string.IsNullOrWhiteSpace(s.PasswordEnv) && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(s.PasswordEnv)),
            });
        });

        g.MapPut("/settings", async (HttpContext ctx, Db db, MailSettingsInput i) =>
        {
            if (i.Port is < 1 or > 65535) throw new ErpException("Cổng SMTP không hợp lệ.");
            if (i.RemindDebtDays is < 1 or > 90) throw new ErpException("Số ngày nhắc lại nợ quá hạn từ 1 đến 90.");
            if (i.RemindAdvanceDays is < 1 or > 90) throw new ErpException("Số ngày nhắc lại hoàn ứng tạm ứng từ 1 đến 90.");
            if (i.RemindPrepayDays is < 1 or > 90) throw new ErpException("Số ngày nhắc lại nhà cung cấp giao hàng cho khoản trả trước từ 1 đến 90.");
            if (i.TodoDigestHour is < 5 or > 11) throw new ErpException("Giờ gửi email việc cần làm từ 5 đến 11 giờ sáng.");
            if (!string.IsNullOrWhiteSpace(i.PasswordEnv) && !System.Text.RegularExpressions.Regex.IsMatch(i.PasswordEnv, "^[A-Za-z_][A-Za-z0-9_]{0,99}$"))
                throw new ErpException("Tên biến môi trường chứa mật khẩu chỉ gồm chữ, số, gạch dưới.");
            if (!string.IsNullOrWhiteSpace(i.FromAddress) && !IsEmail(i.FromAddress)) throw new ErpException("Địa chỉ gửi không hợp lệ.");
            if (i.Enabled && (string.IsNullOrWhiteSpace(i.Host) || string.IsNullOrWhiteSpace(i.FromAddress)))
                throw new ErpException("Bật gửi thư cần máy chủ SMTP và địa chỉ gửi.");
            await using var conn = await db.OpenAsync();
            await conn.ExecuteAsync("""
                insert into mail_settings(company_id, enabled, host, port, use_tls, username, password_env, from_address, from_name, remind_overdue,
                                          remind_debt, remind_debt_days, notify_recurring, todo_digest, todo_digest_hour, remind_advance, remind_advance_days,
                                          remind_other, remind_prepay, remind_prepay_days, updated_by)
                values (@companyId, @Enabled, @host, @Port, @UseTls, @user, @env, @from, @name, @RemindOverdue, @RemindDebt, @RemindDebtDays, @NotifyRecurring,
                        @TodoDigest, @TodoDigestHour, @RemindAdvance, @RemindAdvanceDays, @RemindOther, @RemindPrepay, @RemindPrepayDays, @userId)
                on conflict (company_id) do update set enabled = excluded.enabled, host = excluded.host, port = excluded.port, use_tls = excluded.use_tls,
                    username = excluded.username, password_env = excluded.password_env, from_address = excluded.from_address,
                    from_name = excluded.from_name, remind_overdue = excluded.remind_overdue, remind_debt = excluded.remind_debt,
                    remind_debt_days = excluded.remind_debt_days, notify_recurring = excluded.notify_recurring,
                    todo_digest = excluded.todo_digest, todo_digest_hour = excluded.todo_digest_hour, remind_advance = excluded.remind_advance,
                    remind_advance_days = excluded.remind_advance_days, remind_other = excluded.remind_other, remind_prepay = excluded.remind_prepay,
                    remind_prepay_days = excluded.remind_prepay_days, updated_by = excluded.updated_by, updated_at = now()
                """, new { companyId = ctx.CompanyId(), i.Enabled, host = Blank(i.Host), i.Port, i.UseTls, user = Blank(i.Username), env = Blank(i.PasswordEnv),
                    from = Blank(i.FromAddress), name = Blank(i.FromName), i.RemindOverdue, i.RemindDebt, i.RemindDebtDays, i.NotifyRecurring, i.TodoDigest, i.TodoDigestHour,
                    i.RemindAdvance, i.RemindAdvanceDays, i.RemindOther, i.RemindPrepay, i.RemindPrepayDays, userId = ctx.UserId() });
            await Audit.WriteAsync(conn, null, ctx.CompanyId(), ctx.UserId(), "update", "mail_settings", ctx.CompanyId(), i.Enabled ? "on" : "off");
            return Results.Ok();
        });

        g.MapPost("/test", async (HttpContext ctx, Db db, MailTestInput input) =>
        {
            if (!IsEmail(input.To)) throw new ErpException("Địa chỉ nhận không hợp lệ.");
            await using var conn = await db.OpenAsync();
            var s = await Mailer.LoadAsync(conn, ctx.CompanyId());
            await Mailer.SendAsync(conn, ctx.CompanyId(), s!, "test", input.To.Trim(), "Thư thử từ Scarlet Sails ERP",
                "<p>Cấu hình gửi thư của đơn vị hoạt động bình thường.</p>");
            return Results.Ok();
        });

        // Email việc cần làm: gửi ngay cho mọi người nhận (lượt nền hôm nay không gửi lại) / gửi thử một địa chỉ.
        g.MapPost("/todo-digest/send-now", async (HttpContext ctx, Db db, TodoDigestService svc) =>
        {
            await using var conn = await db.OpenAsync();
            var r = await svc.SendAsync(conn, ctx.CompanyId(), TodoDigest.VnNow(DateTime.UtcNow).Date, TodoDigestService.Mode.Manual, null);
            return Results.Ok(new { items = r.Items, recipients = r.Recipients, sent = r.Sent, note = r.Note });
        });

        g.MapPost("/todo-digest/test", async (HttpContext ctx, Db db, TodoDigestService svc, MailTestInput input) =>
        {
            if (!IsEmail(input.To)) throw new ErpException("Địa chỉ nhận không hợp lệ.");
            await using var conn = await db.OpenAsync();
            var r = await svc.SendAsync(conn, ctx.CompanyId(), TodoDigest.VnNow(DateTime.UtcNow).Date, TodoDigestService.Mode.Test, input.To);
            return Results.Ok(new { items = r.Items, recipients = r.Recipients, sent = r.Sent, note = r.Note });
        });

        g.MapGet("/log", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select id, kind, to_address, subject, status, error, created_at from mail_log
                where company_id = @companyId order by id desc limit 200
                """, new { companyId = ctx.CompanyId() }));
        });
    }

    internal static bool IsEmail(string? s)
        => !string.IsNullOrWhiteSpace(s) && System.Net.Mail.MailAddress.TryCreate(s.Trim(), out var a) && a.Address == s.Trim();

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}

/// <summary>
/// Nhắc việc CRM quá hạn qua email: mỗi người một thư liệt kê các hoạt động chưa xong đã quá hạn và chưa nhắc
/// (đổi hạn thì nhắc lại). Chỉ đơn vị bật gửi thư và bật nhắc việc. Nhiều tiến trình API chạy cùng lúc: khoá advisory.
/// </summary>
public sealed class CrmReminderService(Db db, ILogger<CrmReminderService> log)
{
    private sealed record Due(int Id, string Kind, string Subject, DateTime DueAt, int UserId, string Email, string FullName,
        string? OppCode, string? OppName, string? Customer);

    public async Task<int> RunAsync(int? onlyCompany, CancellationToken ct = default)
    {
        await using var conn = await db.OpenAsync();
        if (!await conn.ExecuteScalarAsync<bool>("select pg_try_advisory_lock(hashtext('crm-reminders'))")) return 0;
        try
        {
            var companies = (await conn.QueryAsync<int>("""
                select company_id from mail_settings where enabled and remind_overdue and (@onlyCompany::int is null or company_id = @onlyCompany)
                """, new { onlyCompany })).ToList();
            var sent = 0;
            foreach (var companyId in companies)
            {
                var s = await Mailer.LoadAsync(conn, companyId);
                var due = (await conn.QueryAsync<Due>("""
                    select a.id as "Id", a.kind as "Kind", a.subject as "Subject", a.due_at::timestamp as "DueAt", u.id as "UserId",
                           u.email as "Email", u.full_name as "FullName", o.code as "OppCode", o.name as "OppName",
                           coalesce(p.name, o.company_name) as "Customer"
                    from crm_activities a join users u on u.id = a.user_id
                    left join crm_opportunities o on o.id = a.opportunity_id
                    left join partners p on p.id = coalesce(a.partner_id, o.partner_id)
                    where a.company_id = @companyId and not a.done and a.due_at < now() and a.reminded_at is null
                      and u.is_active and coalesce(u.email, '') <> ''
                    order by u.id, a.due_at
                    """, new { companyId })).ToList();
                foreach (var g in due.GroupBy(d => d.UserId))
                {
                    var first = g.First();
                    if (!MailEndpoints.IsEmail(first.Email)) continue;
                    try
                    {
                        await Mailer.SendAsync(conn, companyId, s!, "crm-reminder", first.Email,
                            $"[CRM] {g.Count()} việc quá hạn cần xử lý", Body(first.FullName, g.ToList()), ct);
                        await conn.ExecuteAsync("update crm_activities set reminded_at = now() where id = any(@ids)", new { ids = g.Select(x => x.Id).ToArray() });
                        sent++;
                    }
                    catch (ErpException ex)
                    {
                        log.LogWarning("Nhắc việc CRM đơn vị {Company} gửi {To} lỗi: {Error}", companyId, first.Email, ex.Message);
                    }
                }
            }
            return sent;
        }
        finally
        {
            await conn.ExecuteAsync("select pg_advisory_unlock(hashtext('crm-reminders'))");
        }
    }

    private static readonly Dictionary<string, string> KindName = new()
    {
        ["call"] = "Gọi điện", ["meeting"] = "Gặp mặt", ["email"] = "Gửi thư", ["task"] = "Công việc", ["note"] = "Ghi chú",
    };

    private static string Body(string name, List<Due> items)
    {
        var sb = new StringBuilder();
        sb.Append($"<p>Chào {Mailer.Esc(name)},</p><p>Các việc chăm sóc khách hàng sau đã quá hạn:</p>");
        sb.Append("<table cellpadding=\"6\" style=\"border-collapse:collapse\" border=\"1\"><tr><th>Hạn</th><th>Loại</th><th>Nội dung</th><th>Cơ hội</th><th>Khách hàng</th></tr>");
        foreach (var d in items)
            sb.Append($"<tr><td>{d.DueAt.ToString("dd'/'MM'/'yyyy HH:mm", CultureInfo.InvariantCulture)}</td><td>{Mailer.Esc(KindName.GetValueOrDefault(d.Kind, d.Kind))}</td>" +
                      $"<td>{Mailer.Esc(d.Subject)}</td><td>{Mailer.Esc(d.OppCode is null ? "" : $"{d.OppCode} – {d.OppName}")}</td><td>{Mailer.Esc(d.Customer)}</td></tr>");
        sb.Append("</table><p>Mở CRM › Hoạt động để cập nhật. Thư gửi tự động, không cần trả lời.</p>");
        return sb.ToString();
    }
}

/// <summary>Chạy nhắc việc định kỳ (mặc định 15 phút; tắt bằng Reminders:Enabled=false).</summary>
public sealed class CrmReminderWorker(CrmReminderService svc, IConfiguration cfg, ILogger<CrmReminderWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (string.Equals(cfg["Reminders:Enabled"], "false", StringComparison.OrdinalIgnoreCase)) return;
        var minutes = int.TryParse(cfg["Reminders:IntervalMinutes"], out var m) && m > 0 ? m : 15;
        try { await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken); } catch (OperationCanceledException) { return; }
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var n = await svc.RunAsync(null, stoppingToken);
                if (n > 0) log.LogInformation("Đã gửi {Count} thư nhắc việc CRM.", n);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "Nhắc việc CRM lỗi.");
            }
            try { await Task.Delay(TimeSpan.FromMinutes(minutes), stoppingToken); } catch (OperationCanceledException) { return; }
        }
    }
}
