using System.Globalization;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record ApprovalReminderInput(bool Enabled, int OverdueHours, int RepeatHours, int MaxReminders, bool Escalate, int EscalateAfter, int[]? EscalateUserIds,
    int SendFromHour, int SendToHour, bool WeekdaysOnly);

public sealed record ApprovalReminderResult(int Sent, int Failed, int Skipped, int Escalated);

/// <summary>Nhắc duyệt quá hạn (207): cấu hình theo đơn vị (quản trị), chạy ngay, nhật ký; tác vụ nền approval-reminders.</summary>
public static class ApprovalReminderEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/approval-reminders").RequireAuthorization().CompanyScope().RequirePerm(Perm.SysAdmin);

        g.MapGet("/settings", async (HttpContext ctx, Db db) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var s = await ApprovalReminderService.SettingsAsync(conn, companyId) ?? new ApprovalReminderSettings { CompanyId = companyId };
            var mail = await Mailer.LoadAsync(conn, companyId);
            var users = await conn.QueryAsync("""
                select u.id, u.full_name, u.username, coalesce(u.email, '') <> '' as has_email from users u
                where u.is_active and (u.is_admin or exists(select 1 from user_companies uc where uc.user_id = u.id and uc.company_id = @companyId))
                order by u.full_name
                """, new { companyId });
            var pending = await conn.QuerySingleAsync<(int Pending, int Overdue)>("""
                select count(*)::int, count(*) filter (where now() - l.since >= make_interval(hours => @OverdueHours))::int
                from approval_requests a cross join lateral (select approval_level_since(a.id) as since) l
                where a.company_id = @companyId and a.status = 'pending'
                """, new { companyId, s.OverdueHours });
            return Results.Ok(new { settings = s, mail_ready = mail is { Enabled: true }, users, pending = pending.Pending, overdue = pending.Overdue });
        });

        g.MapPut("/settings", async (HttpContext ctx, Db db, ApprovalReminderInput i) =>
        {
            var companyId = ctx.CompanyId();
            var s = new ApprovalReminderSettings
            {
                CompanyId = companyId, Enabled = i.Enabled, OverdueHours = i.OverdueHours, RepeatHours = i.RepeatHours, MaxReminders = i.MaxReminders, Escalate = i.Escalate,
                EscalateAfter = i.EscalateAfter, EscalateUserIds = (i.EscalateUserIds ?? []).Distinct().ToArray(), SendFromHour = i.SendFromHour, SendToHour = i.SendToHour,
                WeekdaysOnly = i.WeekdaysOnly,
            };
            var errors = ApprovalReminderRules.Validate(s);
            if (errors.Count > 0) throw new ErpException(string.Join(" ", errors));
            await using var conn = await db.OpenAsync();
            if (s.EscalateUserIds.Length > 0)
            {
                var ok = await conn.ExecuteScalarAsync<int>("""
                    select count(*) from users u where u.id = any(@ids) and u.is_active
                      and (u.is_admin or exists(select 1 from user_companies uc where uc.user_id = u.id and uc.company_id = @companyId))
                    """, new { ids = s.EscalateUserIds, companyId });
                if (ok != s.EscalateUserIds.Length) throw new ErpException("Người nhận báo lên phải là người dùng đang hoạt động của đơn vị.");
            }
            await conn.ExecuteAsync("""
                insert into approval_reminder_settings(company_id, enabled, overdue_hours, repeat_hours, max_reminders, escalate, escalate_after, escalate_user_ids,
                    send_from_hour, send_to_hour, weekdays_only)
                values (@CompanyId, @Enabled, @OverdueHours, @RepeatHours, @MaxReminders, @Escalate, @EscalateAfter, @EscalateUserIds, @SendFromHour, @SendToHour, @WeekdaysOnly)
                on conflict (company_id) do update set enabled = excluded.enabled, overdue_hours = excluded.overdue_hours, repeat_hours = excluded.repeat_hours,
                    max_reminders = excluded.max_reminders, escalate = excluded.escalate, escalate_after = excluded.escalate_after, escalate_user_ids = excluded.escalate_user_ids,
                    send_from_hour = excluded.send_from_hour, send_to_hour = excluded.send_to_hour, weekdays_only = excluded.weekdays_only, updated_at = now()
                """, s);
            return Results.Ok(new { ok = true });
        });

        // Chạy ngay cho đơn vị đang chọn: bỏ qua khung giờ gửi, vẫn theo ngưỡng quá hạn / nhắc lại / số lần.
        g.MapPost("/run", async (HttpContext ctx, ApprovalReminderService svc) =>
        {
            var r = await svc.RunAsync(ctx.CompanyId(), DateTime.UtcNow, true, ctx.RequestAborted);
            return Results.Ok(r);
        });

        g.MapGet("/log", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select l.id, l.request_id, a.doc_no, a.doc_type, a.amount, l.level, a.levels, l.kind, l.recipients, l.status, l.error, l.trigger, l.at
                from approval_reminder_log l join approval_requests a on a.id = l.request_id
                where l.company_id = @companyId order by l.id desc limit 500
                """, new { companyId = ctx.CompanyId() }));
        });
    }
}

public sealed class ApprovalReminderService(Db db, ILogger<ApprovalReminderService> log)
{
    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");

    internal static Task<ApprovalReminderSettings?> SettingsAsync(NpgsqlConnection conn, int companyId)
        => conn.QuerySingleOrDefaultAsync<ApprovalReminderSettings>("""
            select company_id, enabled, overdue_hours, repeat_hours, max_reminders, escalate, escalate_after, escalate_user_ids, send_from_hour, send_to_hour, weekdays_only
            from approval_reminder_settings where company_id = @companyId
            """, new { companyId })!;

    private sealed class Pending
    {
        public long Id { get; set; }
        public string? DocNo { get; set; }
        public decimal Amount { get; set; }
        public string RuleName { get; set; } = "";
        public int Level { get; set; }
        public int Levels { get; set; }
        public int? SubmittedBy { get; set; }
        public string? Submitter { get; set; }
        public string StepName { get; set; } = "";
        public string? Approver { get; set; }
        public DateTime Since { get; set; }
        public int Attempts { get; set; }
        public DateTime? LastAt { get; set; }
        public bool Escalated { get; set; }
    }

    /// <summary>
    /// Lượt nhắc: đơn vị bật nhắc + bật gửi thư; tự động thì chỉ trong khung giờ. onlyCompany + manual: chạy ngay từ màn cấu hình.
    /// </summary>
    public async Task<ApprovalReminderResult> RunAsync(int? onlyCompany, DateTime utcNow, bool manual, CancellationToken ct)
    {
        await using var conn = await db.OpenAsync();
        if (!await conn.ExecuteScalarAsync<bool>("select pg_try_advisory_lock(hashtext('approval-reminders'))")) return new(0, 0, 0, 0);
        int sent = 0, failed = 0, skipped = 0, escalated = 0;
        try
        {
            var vnNow = TodoDigest.VnNow(utcNow);
            var list = (await conn.QueryAsync<ApprovalReminderSettings>("""
                select s.company_id, s.enabled, s.overdue_hours, s.repeat_hours, s.max_reminders, s.escalate, s.escalate_after, s.escalate_user_ids,
                       s.send_from_hour, s.send_to_hour, s.weekdays_only
                from approval_reminder_settings s join companies c on c.id = s.company_id
                where s.enabled and c.is_active and (@onlyCompany::int is null or s.company_id = @onlyCompany)
                """, new { onlyCompany })).ToList();
            foreach (var s in list)
            {
                ct.ThrowIfCancellationRequested();
                if (!manual && !ApprovalReminderRules.InWindow(vnNow, s)) continue;
                var mail = await Mailer.LoadAsync(conn, s.CompanyId);
                if (mail is null || !mail.Enabled)
                {
                    if (manual) throw new ErpException("Chưa bật gửi thư của đơn vị (Hệ thống › Cấu hình gửi thư).");
                    continue;
                }
                var rows = await conn.QueryAsync<Pending>("""
                    select a.id, a.doc_no, a.amount, a.rule_name, a.current_level as level, a.levels, a.submitted_by, su.full_name as submitter,
                           st.name as step_name, approval_approver_names(st.user_id, st.user_ids, st.role_id) as approver,
                           approval_level_since(a.id) as since,
                           (select count(*)::int from approval_reminder_log l where l.request_id = a.id and l.level = a.current_level and l.kind = 'remind') as attempts,
                           (select max(l.at) from approval_reminder_log l where l.request_id = a.id and l.level = a.current_level and l.kind = 'remind') as last_at,
                           exists(select 1 from approval_reminder_log l where l.request_id = a.id and l.level = a.current_level and l.kind = 'escalate') as escalated
                    from approval_requests a
                    join approval_request_steps st on st.request_id = a.id and st.level = a.current_level
                    left join users su on su.id = a.submitted_by
                    where a.company_id = @CompanyId and a.status = 'pending'
                    order by a.id
                    """, new { s.CompanyId });
                var now = utcNow;
                foreach (var r in rows)
                {
                    var since = DateTime.SpecifyKind(r.Since, DateTimeKind.Utc);
                    var last = r.LastAt is { } la ? DateTime.SpecifyKind(la, DateTimeKind.Utc) : (DateTime?)null;
                    var attempts = r.Attempts;
                    var wait = ApprovalReminderRules.WaitLabel((now - since).TotalHours);
                    if (ApprovalReminderRules.ShouldRemind(now, since, attempts, last, s))
                    {
                        var to = (await conn.QueryAsync<string>("""
                            select distinct u.email from users u
                            where u.is_active and coalesce(u.email, '') <> '' and u.id is distinct from @SubmittedBy
                              and approval_actor_for(@Id, @Level, u.id, current_date) is not null
                              and (u.is_admin or exists(select 1 from user_companies uc where uc.user_id = u.id and uc.company_id = @CompanyId))
                            """, new { r.Id, r.Level, r.SubmittedBy, s.CompanyId })).ToList();
                        var subject = $"[ERP] Nhắc duyệt: {r.DocNo} đã chờ {wait} (cấp {r.Level}/{r.Levels})";
                        var body = $"<p>{Mailer.Esc(r.Submitter)} gửi duyệt <b>{Mailer.Esc(r.DocNo)}</b> — {r.Amount.ToString("N0", Vi)} đ, quy trình \"{Mailer.Esc(r.RuleName)}\".</p>" +
                                   $"<p>Cấp {r.Level} ({Mailer.Esc(r.StepName)}) đã chờ <b>{wait}</b>, quá thời hạn {s.OverdueHours} giờ đơn vị đặt. " +
                                   $"Lần nhắc {attempts + 1}/{s.MaxReminders}.</p><p>Mở ERP › Tổng quan › Phê duyệt chứng từ để duyệt hoặc từ chối.</p>";
                        var (st, err) = await SendAllAsync(conn, s.CompanyId, mail, to, subject, body, ct);
                        await LogAsync(conn, s.CompanyId, r.Id, r.Level, "remind", to, st, err ?? (to.Count == 0 ? "Không có người duyệt cấp này có email." : null), manual);
                        attempts++;
                        if (st == "sent") sent++; else if (st == "failed") failed++; else skipped++;
                    }
                    if (ApprovalReminderRules.ShouldEscalate(attempts, r.Escalated, s))
                    {
                        var to = (await conn.QueryAsync<string>("""
                            select distinct u.email from users u
                            where u.id = any(@ids) and u.is_active and coalesce(u.email, '') <> ''
                              and (u.is_admin or exists(select 1 from user_companies uc where uc.user_id = u.id and uc.company_id = @CompanyId))
                            """, new { ids = s.EscalateUserIds, s.CompanyId })).ToList();
                        var subject = $"[ERP] Duyệt quá hạn: {r.DocNo} chờ cấp {r.Level}/{r.Levels} đã {wait}";
                        var body = $"<p><b>{Mailer.Esc(r.DocNo)}</b> — {r.Amount.ToString("N0", Vi)} đ (quy trình \"{Mailer.Esc(r.RuleName)}\", người gửi {Mailer.Esc(r.Submitter)}) " +
                                   $"đang chờ cấp {r.Level} ({Mailer.Esc(r.StepName)}) — người duyệt: {Mailer.Esc(r.Approver)}.</p>" +
                                   $"<p>Đã chờ <b>{wait}</b>, đã nhắc {attempts} lần mà chưa xử lý.</p>";
                        var (st, err) = await SendAllAsync(conn, s.CompanyId, mail, to, subject, body, ct);
                        await LogAsync(conn, s.CompanyId, r.Id, r.Level, "escalate", to, st, err ?? (to.Count == 0 ? "Người nhận báo lên không có email." : null), manual);
                        if (st == "sent") escalated++; else if (st == "failed") failed++; else skipped++;
                    }
                }
            }
            return new(sent, failed, skipped, escalated);
        }
        finally
        {
            await conn.ExecuteAsync("select pg_advisory_unlock(hashtext('approval-reminders'))");
        }
    }

    private async Task<(string Status, string? Error)> SendAllAsync(NpgsqlConnection conn, int companyId, MailSettings mail, List<string> to, string subject, string body,
        CancellationToken ct)
    {
        if (to.Count == 0) return ("skipped", null);
        var errors = new List<string>();
        var ok = 0;
        foreach (var addr in to)
        {
            try { await Mailer.SendAsync(conn, companyId, mail, "approval-remind", addr, subject, body, ct); ok++; }
            catch (ErpException e)
            {
                errors.Add(e.Message);
                log.LogWarning("Nhắc duyệt đơn vị {Company} tới {To}: {Msg}", companyId, addr, e.Message);
            }
        }
        return (ok > 0 ? "sent" : "failed", errors.Count > 0 ? string.Join("; ", errors) : null);
    }

    private static Task LogAsync(NpgsqlConnection conn, int companyId, long requestId, int level, string kind, List<string> to, string status, string? error, bool manual)
        => conn.ExecuteAsync("""
            insert into approval_reminder_log(company_id, request_id, level, kind, recipients, status, error, trigger)
            values (@companyId, @requestId, @level, @kind, @recipients, @status, @error, @trigger)
            """, new { companyId, requestId, level, kind, recipients = to.Count == 0 ? null : string.Join(", ", to), status, error, trigger = manual ? "manual" : "auto" });
}
