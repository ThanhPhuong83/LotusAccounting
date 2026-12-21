using System.Data;
using System.Diagnostics;
using System.Text;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Vận hành hệ thống (193): đánh giá sao lưu / khôi phục thử (script máy chủ ghi ops_backup_runs), tác vụ nền, lỗi, ổ đĩa;
/// giữ trạng thái cảnh báo (ops_alerts) để email không gửi lặp; dọn lịch sử tác vụ cũ.
/// </summary>
public sealed class OpsService(Db db, JobRegistry registry, JobControl control, AttachmentStore store, IConfiguration config, IHostEnvironment env)
{
    public static readonly DateTime AppStartedAt = Process.GetCurrentProcess().StartTime.ToUniversalTime();

    public static Task<OpsSettings> SettingsAsync(IDbConnection conn)
        => conn.QuerySingleAsync<OpsSettings>($"select {OpsSettings.SelectColumns} from ops_settings where id = 1");

    private const string BackupCols = """
        id as "Id", kind as "Kind", started_at as "StartedAt", finished_at as "FinishedAt", status as "Status", host as "Host", db_name as "DbName",
        file_path as "FilePath", size_bytes as "SizeBytes", tables_count as "TablesCount", rows_total as "RowsTotal", files_count as "FilesCount",
        files_bytes as "FilesBytes", files_bad as "FilesBad", tables_mismatch as "TablesMismatch", duration_ms as "DurationMs", backup_run_id as "BackupRunId",
        backup_age_hours as "BackupAgeHours", offsite_status as "OffsiteStatus", offsite_note as "OffsiteNote", disk_free_pct as "DiskFreePct", message as "Message"
        """;

    public static Task<IEnumerable<BackupRunRow>> BackupRunsAsync(IDbConnection conn, string kind, int limit)
        => conn.QueryAsync<BackupRunRow>($"select {BackupCols} from ops_backup_runs where kind = @kind order by finished_at desc, id desc limit @limit", new { kind, limit });

    public async Task<List<JobView>> JobsAsync(IDbConnection conn)
    {
        var st = (await conn.QueryAsync<JobStatusRow>("""
            select job as "Job", last_started_at as "LastStartedAt", last_finished_at as "LastFinishedAt", last_status as "LastStatus", last_items as "LastItems",
                   last_message as "LastMessage", last_error as "LastError", last_ok_at as "LastOkAt", last_error_at as "LastErrorAt",
                   consecutive_errors as "ConsecutiveErrors", runs_total as "RunsTotal", running as "Running"
            from job_status
            """)).ToDictionary(r => r.Job);
        await control.RefreshAsync(conn, false);
        return registry.All.Select(j =>
        {
            var o = control.Get(j.Key);
            return new JobView(j.Key, j.Label, j.Description, control.Interval(j), j.Enabled, j.Enabled ? null : j.DisabledReason,
                st.GetValueOrDefault(j.Key), o?.Paused == true, o?.Note, j.Interval);
        }).ToList();
    }

    /// <summary>Ổ đĩa của máy chủ API: thư mục ứng dụng, thư mục tệp đính kèm, thư mục khoá mã hoá — các thư mục chung một ổ gộp một dòng.</summary>
    public List<DiskInfo> Disks()
    {
        var paths = new List<(string Label, string Path)> { ("Ứng dụng", env.ContentRootPath) };
        if (store.Root is { } root) paths.Add(("Tệp đính kèm", root));
        if (config["DataProtection:KeysPath"] is { Length: > 0 } keys) paths.Add(("Khoá mã hoá", keys));
        var groups = new List<(string Key, List<string> Labels, List<string> Paths, long Total, long Free)>();
        foreach (var (label, path) in paths)
        {
            try
            {
                var full = Path.GetFullPath(path);
                var d = new DriveInfo(OperatingSystem.IsWindows() ? Path.GetPathRoot(full)! : full);
                if (!d.IsReady) continue;
                // Windows: theo ký tự ổ; Linux: cùng tổng dung lượng coi là cùng hệ tệp (DriveInfo không cho biết điểm gắn).
                var key = OperatingSystem.IsWindows() ? d.Name.ToUpperInvariant() : d.TotalSize.ToString();
                var i = groups.FindIndex(g => g.Key == key);
                if (i < 0) groups.Add((key, [label], [full], d.TotalSize, d.AvailableFreeSpace));
                else { groups[i].Labels.Add(label); groups[i].Paths.Add(full); }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                // Thư mục không truy cập được — bỏ qua dòng này.
            }
        }
        return groups.Select(g => new DiskInfo(string.Join(" + ", g.Labels), string.Join("; ", g.Paths), g.Total, g.Free)).ToList();
    }

    public async Task<OpsSnapshot> SnapshotAsync(IDbConnection conn)
    {
        var lastBackup = (await BackupRunsAsync(conn, "backup", 1)).FirstOrDefault();
        var lastOk = await conn.QuerySingleOrDefaultAsync<BackupRunRow>(
            $"select {BackupCols} from ops_backup_runs where kind = 'backup' and status = 'ok' order by finished_at desc, id desc limit 1");
        var lastDrill = (await BackupRunsAsync(conn, "restore_drill", 1)).FirstOrDefault();
        var errors = await conn.ExecuteScalarAsync<long>("select count(*) from error_events where at > now() - interval '24 hours'");
        return new OpsSnapshot(lastBackup, lastOk, lastDrill, await JobsAsync(conn), errors, Disks(), AppStartedAt);
    }

    private sealed record AlertRow(string Key, string Level, string Title, DateTime? NotifiedAt, string? NotifiedLevel, DateTime? ResolvedAt, bool ResolvedNotified);

    /// <summary>Một lượt kiểm tra (tác vụ nền "Theo dõi vận hành" / nút Kiểm tra ngay).</summary>
    public async Task<JobResult> CheckAsync(CancellationToken ct)
    {
        await using var conn = await db.OpenAsync(ct);
        var cfg = await SettingsAsync(conn);
        var now = DateTime.UtcNow;
        var checks = OpsRules.Evaluate(await SnapshotAsync(conn), cfg, now);
        var active = checks.Where(c => c.Level != OpsRules.Ok).ToList();

        // Cập nhật cảnh báo đang mở: mới / đổi mức / mở lại sau khi đã ổn; hết → đánh dấu đã ổn.
        foreach (var c in active)
            await conn.ExecuteAsync("""
                insert into ops_alerts (key, level, title, message) values (@Key, @Level, @Title, @Message)
                on conflict (key) do update set level = excluded.level, title = excluded.title, message = excluded.message, last_seen_at = now(),
                    first_at = case when ops_alerts.resolved_at is null then ops_alerts.first_at else now() end,
                    notified_at = case when ops_alerts.resolved_at is null then ops_alerts.notified_at end,
                    notified_level = case when ops_alerts.resolved_at is null then ops_alerts.notified_level end,
                    resolved_at = null, resolved_notified = false
                """, c);
        var activeKeys = active.Select(c => c.Key).ToArray();
        await conn.ExecuteAsync("update ops_alerts set resolved_at = now() where resolved_at is null and not (key = any(@activeKeys))", new { activeKeys });
        // Đã ổn mà chưa từng báo → không cần báo "đã ổn".
        await conn.ExecuteAsync("delete from ops_alerts where resolved_at is not null and notified_at is null");

        var stored = (await conn.QueryAsync<AlertRow>("""
            select key as "Key", level as "Level", title as "Title", notified_at as "NotifiedAt", notified_level as "NotifiedLevel", resolved_at as "ResolvedAt",
                   resolved_notified as "ResolvedNotified" from ops_alerts
            """)).ToList();
        var sent = 0;
        string? notifyError = null;
        var notified = false;
        if (!cfg.NotifyEnabled)
            await conn.ExecuteAsync("delete from ops_alerts where resolved_at is not null");
        else
        {
            var plan = OpsRules.PlanNotify(checks, stored.Select(s => new AlertState(s.Key, s.Level, s.NotifiedAt, s.NotifiedLevel, s.ResolvedAt, s.ResolvedNotified)).ToList(),
                now, cfg.RenotifyHours);
            if (plan.Any)
            {
                notified = true;
                try
                {
                    var resolvedTitles = stored.Where(s => plan.Resolved.Contains(s.Key)).Select(s => s.Title).ToList();
                    await SendAsync(conn, cfg, OpsRules.Subject(plan.Alerts, resolvedTitles.Count), DigestHtml(plan.Alerts, active, resolvedTitles), ct);
                    var keys = plan.Alerts.Select(a => a.Key).ToArray();
                    await conn.ExecuteAsync("update ops_alerts set notified_at = now(), notified_level = level where key = any(@keys)", new { keys });
                    await conn.ExecuteAsync("delete from ops_alerts where key = any(@resolved)", new { resolved = plan.Resolved.ToArray() });
                    sent = plan.Alerts.Count + plan.Resolved.Count;
                }
                catch (ErpException e)
                {
                    notifyError = e.Message;
                }
            }
        }
        await conn.ExecuteAsync("""
            update ops_state set last_check_at = now(),
                   last_notify_at = case when @notified then now() else last_notify_at end,
                   last_notify_error = case when @notified then @notifyError else last_notify_error end
            where id = 1
            """, new { notified, notifyError });
        var purged = await conn.ExecuteAsync("delete from job_runs where started_at < now() - make_interval(days => @d)", new { d = cfg.JobRunsKeepDays });

        var crit = active.Count(c => c.Level == OpsRules.Crit);
        var msg = active.Count == 0 ? "Mọi mục ổn." : $"{active.Count} cảnh báo ({crit} nghiêm trọng)";
        if (sent > 0) msg += $"; đã gửi email {sent} mục";
        if (purged > 0) msg += $"; xoá {purged} dòng lịch sử tác vụ cũ";
        return new JobResult(sent, msg, notifyError is null ? 0 : 1, notifyError is null ? null : "Gửi email cảnh báo chưa được — " + notifyError);
    }

    /// <summary>Người nhận: danh sách của màn Vận hành; trống thì như nhật ký lỗi (trống nữa: người dùng quản trị).</summary>
    public static async Task<List<string>> RecipientsAsync(IDbConnection conn, OpsSettings cfg)
    {
        var own = ErrorRules.ParseEmails(cfg.NotifyEmails, out _);
        if (own.Count > 0) return own;
        var el = await conn.QuerySingleAsync<string>("select notify_emails from error_log_settings where id = 1");
        return await ErrorLogService.RecipientsAsync(conn, el);
    }

    public static async Task<int?> MailCompanyAsync(IDbConnection conn, OpsSettings cfg)
        => await ErrorLogService.MailCompanyAsync(conn,
            cfg.NotifyCompanyId ?? await conn.ExecuteScalarAsync<int?>("select notify_company_id from error_log_settings where id = 1"));

    private static async Task<List<string>> SendAsync(IDbConnection conn, OpsSettings cfg, string subject, string html, CancellationToken ct)
    {
        var to = await RecipientsAsync(conn, cfg);
        if (to.Count == 0) throw new ErpException("Chưa có email nhận cảnh báo: khai báo ở Vận hành hệ thống hoặc nhập email cho người dùng quản trị.");
        var companyId = await MailCompanyAsync(conn, cfg) ?? throw new ErpException("Chưa có đơn vị nào bật gửi thư — vào Hệ thống › Cấu hình thư điện tử.");
        var mail = await Mailer.LoadAsync(conn, companyId);
        Mailer.EnsureReady(mail);
        var failed = new List<string>();
        foreach (var addr in to)
        {
            try { await Mailer.SendAsync(conn, companyId, mail!, "ops-alert", addr, subject, html, ct); }
            catch (ErpException e) { failed.Add(e.Message); }
        }
        if (failed.Count == to.Count) throw new ErpException(failed[0]);
        return to;
    }

    private string DigestHtml(IReadOnlyList<OpsCheck> changed, IReadOnlyList<OpsCheck> active, IReadOnlyList<string> resolved)
    {
        var baseUrl = config["App:PublicBaseUrl"]?.TrimEnd('/');
        var sb = new StringBuilder();
        static string Color(string level) => level == OpsRules.Crit ? "#b42318" : "#b54708";
        if (changed.Count > 0)
        {
            sb.Append("<p>Các mục vận hành cần xử lý:</p>");
            sb.Append("<table cellpadding=\"6\" cellspacing=\"0\" border=\"1\" style=\"border-collapse:collapse;font-family:Arial,sans-serif;font-size:13px\">");
            sb.Append("<tr style=\"background:#f2f2f2\"><th>Mức</th><th>Mục</th><th>Tình trạng</th></tr>");
            foreach (var c in changed.OrderBy(c => c.Level == OpsRules.Crit ? 0 : 1))
                sb.Append("<tr><td style=\"color:").Append(Color(c.Level)).Append(";font-weight:bold\">").Append(Mailer.Esc(OpsRules.LevelLabels[c.Level]))
                  .Append("</td><td>").Append(Mailer.Esc(c.Title)).Append("</td><td>").Append(Mailer.Esc(c.Message)).Append("</td></tr>");
            sb.Append("</table>");
        }
        var others = active.Where(a => changed.All(c => c.Key != a.Key)).ToList();
        if (others.Count > 0)
            sb.Append("<p>Còn ").Append(others.Count).Append(" cảnh báo đã báo trước đó chưa xử lý: ")
              .Append(Mailer.Esc(string.Join("; ", others.Select(o => o.Title)))).Append(".</p>");
        if (resolved.Count > 0)
            sb.Append("<p style=\"color:#067647\">Đã ổn trở lại: ").Append(Mailer.Esc(string.Join("; ", resolved))).Append(".</p>");
        sb.Append("<p>Xem chi tiết tại <b>Hệ thống › Vận hành hệ thống</b>")
          .Append(string.IsNullOrEmpty(baseUrl) ? "" : $": <a href=\"{Mailer.Esc(baseUrl)}/#/sys/ops\">{Mailer.Esc(baseUrl)}/#/sys/ops</a>").Append(".</p>");
        sb.Append("<p style=\"color:#666\">Thư tự động; cảnh báo chưa xử lý được nhắc lại theo cấu hình. Đổi ngưỡng / người nhận ở màn Vận hành hệ thống.</p>");
        return sb.ToString();
    }

    public async Task<List<string>> SendTestAsync(CancellationToken ct)
    {
        await using var conn = await db.OpenAsync(ct);
        var cfg = await SettingsAsync(conn);
        return await SendAsync(conn, cfg, "[ERP] Thử gửi cảnh báo vận hành",
            "<p>Thư thử từ màn Vận hành hệ thống. Khi sao lưu, khôi phục thử, tác vụ nền, lỗi hoặc ổ đĩa vượt ngưỡng, phần mềm gửi cảnh báo tới địa chỉ này.</p>", ct);
    }
}

public sealed record JobControlInput(bool Paused, int? IntervalSeconds, string? Note);

public static class OpsEndpoints
{
    private static object JobJson(JobView j, bool running, DateTime now, JobControl.Row? ctl) => new
    {
        key = j.Key, label = j.Label, description = j.Description, interval_seconds = (long)j.Interval.TotalSeconds, interval_label = OpsRules.Interval(j.Interval),
        default_interval_seconds = (long)(j.DefaultInterval ?? j.Interval).TotalSeconds, default_interval_label = OpsRules.Interval(j.DefaultInterval ?? j.Interval),
        custom_interval_seconds = ctl?.IntervalSeconds, paused = j.Paused, control_note = ctl?.Note, control_at = ctl?.UpdatedAt, control_by = ctl?.UpdatedByName,
        enabled = j.Enabled, disabled_reason = j.DisabledReason, running = running || j.Status?.Running == true,
        overdue = OpsRules.Overdue(j, now, OpsService.AppStartedAt), stuck = OpsRules.Stuck(j, now),
        last_started_at = j.Status?.LastStartedAt, last_finished_at = j.Status?.LastFinishedAt, last_status = j.Status?.LastStatus,
        last_items = j.Status?.LastItems, last_message = j.Status?.LastMessage, last_error = j.Status?.LastError, last_ok_at = j.Status?.LastOkAt,
        last_error_at = j.Status?.LastErrorAt, consecutive_errors = j.Status?.ConsecutiveErrors ?? 0, runs_total = j.Status?.RunsTotal ?? 0,
    };

    public static void Map(RouteGroupBuilder root)
    {
        var g = root.MapGroup("/admin/ops").RequireAuthorization().CompanyScope().RequirePerm(Perm.SysAdmin);

        g.MapGet("/status", async (Db db, OpsService svc, JobRunner runner, JobControl control) =>
        {
            await using var conn = await db.OpenAsync();
            var cfg = await OpsService.SettingsAsync(conn);
            var now = DateTime.UtcNow;
            var snap = await svc.SnapshotAsync(conn);
            var checks = OpsRules.Evaluate(snap, cfg, now);
            var level = checks.Any(c => c.Level == OpsRules.Crit) ? OpsRules.Crit : checks.Any(c => c.Level == OpsRules.Warn) ? OpsRules.Warn : OpsRules.Ok;
            var st = await conn.QuerySingleAsync<(DateTime? Check, DateTime? Notify, string? Error)>("select last_check_at, last_notify_at, last_notify_error from ops_state where id = 1");
            var alerts = await conn.QueryAsync("""
                select key, level, title, message, first_at, last_seen_at, notified_at, notified_level from ops_alerts where resolved_at is null order by first_at
                """);
            return Results.Ok(new
            {
                level, checks,
                backups = await OpsService.BackupRunsAsync(conn, "backup", 20),
                drills = await OpsService.BackupRunsAsync(conn, "restore_drill", 10),
                jobs = snap.Jobs.Select(j => JobJson(j, runner.IsRunning(j.Key), now, control.Get(j.Key))),
                disks = snap.Disks.Select(d => new { label = d.Label, path = d.Path, total_bytes = d.TotalBytes, free_bytes = d.FreeBytes, free_pct = d.FreePct }),
                db_size = await conn.ExecuteScalarAsync<long>("select pg_database_size(current_database())"),
                errors_24h = snap.Errors24h, app_started_at = OpsService.AppStartedAt,
                last_check_at = st.Check, last_notify_at = st.Notify, last_notify_error = st.Error, alerts,
            });
        });

        g.MapGet("/backups/{id:long}", async (long id, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var r = await conn.QuerySingleOrDefaultAsync("select *, details::text as details_json from ops_backup_runs where id = @id", new { id })
                ?? throw new ErpException("Không tìm thấy lần sao lưu.", 404);
            return Results.Ok(r);
        });

        g.MapGet("/jobs/{key}/runs", async (string key, Db db, JobRegistry reg, int? limit) =>
        {
            if (reg.Get(key) is null) throw new ErpException("Không có tác vụ này.", 404);
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select r.id, r.started_at, r.finished_at, r.duration_ms, r.status, r.items, r.message, r.error, r.trigger, r.user_id, u.username
                from job_runs r left join users u on u.id = r.user_id
                where r.job = @key order by r.started_at desc, r.id desc limit @n
                """, new { key, n = Math.Clamp(limit ?? 100, 1, 500) }));
        });

        g.MapPost("/jobs/{key}/run", async (string key, HttpContext ctx, Db db, JobRegistry reg, JobRunner runner) =>
        {
            var def = reg.Get(key) ?? throw new ErpException("Không có tác vụ này.", 404);
            if (!def.Enabled) throw new ErpException($"Tác vụ đang tắt trong cấu hình máy chủ ({def.DisabledReason}).");
            if (!runner.StartManual(def, ctx.UserId())) throw new ErpException("Tác vụ đang chạy — đợi lần này xong rồi chạy lại.", 409);
            await using var conn = await db.OpenAsync();
            await Audit.WriteAsync(conn, null, null, ctx.UserId(), "run", "job", 0, $"chạy ngay tác vụ nền {def.Label} ({def.Key})");
            return Results.Accepted();
        });

        // Tạm dừng / chu kỳ riêng (213). Tác vụ tắt trong cấu hình máy chủ không điều khiển được ở đây.
        g.MapPut("/jobs/{key}/control", async (string key, HttpContext ctx, Db db, JobRegistry reg, JobControl control, JobControlInput i) =>
        {
            var def = reg.Get(key) ?? throw new ErpException("Không có tác vụ này.", 404);
            if (!def.Enabled) throw new ErpException($"Tác vụ đang tắt trong cấu hình máy chủ ({def.DisabledReason}) — bật trong cấu hình máy chủ trước.");
            var note = string.IsNullOrWhiteSpace(i.Note) ? null : i.Note.Trim();
            var errs = JobControlRules.Validate(i.Paused, i.IntervalSeconds, note);
            if (errs.Count > 0) throw new ErpException(string.Join(" ", errs));
            if (def.Key == OpsRules.MonitorJob && i.Paused)
                throw new ErpException("Không tạm dừng tác vụ theo dõi vận hành — nó gửi cảnh báo khi các tác vụ khác ngừng chạy.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            if (JobControlRules.IsDefault(i.Paused, i.IntervalSeconds, note))
                await conn.ExecuteAsync("delete from job_overrides where job = @key", new { key }, tx);
            else
                await conn.ExecuteAsync("""
                    insert into job_overrides (job, paused, interval_seconds, note, updated_at, updated_by) values (@key, @Paused, @IntervalSeconds, @note, now(), @by)
                    on conflict (job) do update set paused = excluded.paused, interval_seconds = excluded.interval_seconds, note = excluded.note,
                        updated_at = now(), updated_by = excluded.updated_by
                    """, new { key, i.Paused, i.IntervalSeconds, note, by = ctx.UserId() }, tx);
            var interval = JobControlRules.Effective(def.Interval, i.IntervalSeconds);
            await Audit.WriteAsync(conn, tx, null, ctx.UserId(), "update", "job", 0,
                $"điều khiển tác vụ nền {def.Label} ({def.Key}): {(i.Paused ? "tạm dừng" : "chạy theo lịch")}, chu kỳ {OpsRules.Interval(interval)}"
                + (i.IntervalSeconds is null ? " (theo cấu hình máy chủ)" : "") + (note is null ? "" : $" — {note}"));
            await tx.CommitAsync();
            // Trả kết nối trước khi nạp lại điều khiển (nạp lại mở kết nối riêng).
            await tx.DisposeAsync(); await conn.DisposeAsync();
            await control.RefreshAsync(true);
            control.Wake(def.Key);
            return Results.Ok();
        });

        g.MapPost("/check-now", async (HttpContext ctx, JobRegistry reg, JobRunner runner) =>
        {
            var def = reg.Get(OpsRules.MonitorJob)!;
            if (!await runner.RunManualAsync(def, ctx.UserId(), ctx.RequestAborted)) throw new ErpException("Đang kiểm tra — thử lại sau ít giây.", 409);
            return Results.Ok();
        });

        g.MapGet("/settings", async (Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var cfg = await OpsService.SettingsAsync(conn);
            var companies = await conn.QueryAsync("""
                select c.id, c.code || ' - ' || c.name as label, coalesce(m.enabled, false) and coalesce(m.host, '') <> '' and coalesce(m.from_address, '') <> '' as mail_ready
                from companies c left join mail_settings m on m.company_id = c.id where c.is_active order by c.code
                """);
            return Results.Ok(new
            {
                backup_max_age_hours = cfg.BackupMaxAgeHours, drill_max_age_days = cfg.DrillMaxAgeDays, offsite_required = cfg.OffsiteRequired,
                error_spike_24h = cfg.ErrorSpike24h, disk_min_free_pct = cfg.DiskMinFreePct, job_error_streak = cfg.JobErrorStreak,
                job_runs_keep_days = cfg.JobRunsKeepDays, notify_enabled = cfg.NotifyEnabled, notify_emails = cfg.NotifyEmails,
                notify_company_id = cfg.NotifyCompanyId, renotify_hours = cfg.RenotifyHours, updated_at = cfg.UpdatedAt,
                recipients = await OpsService.RecipientsAsync(conn, cfg), recipients_default = ErrorRules.ParseEmails(cfg.NotifyEmails, out _).Count == 0,
                mail_company_id = await OpsService.MailCompanyAsync(conn, cfg), companies,
            });
        });

        g.MapPut("/settings", async (HttpContext ctx, Db db, OpsSettingsInput i) =>
        {
            if (OpsRules.Validate(i) is { } err) throw new ErpException(err);
            var emails = string.Join(", ", ErrorRules.ParseEmails(i.NotifyEmails, out _));
            await using var conn = await db.OpenAsync();
            if (i.NotifyCompanyId is { } cid && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from companies where id = @cid and is_active)", new { cid }))
                throw new ErpException("Đơn vị gửi thư không tồn tại.");
            await conn.ExecuteAsync("""
                update ops_settings set backup_max_age_hours = @BackupMaxAgeHours, drill_max_age_days = @DrillMaxAgeDays, offsite_required = @OffsiteRequired,
                       error_spike_24h = @ErrorSpike24h, disk_min_free_pct = @DiskMinFreePct, job_error_streak = @JobErrorStreak, job_runs_keep_days = @JobRunsKeepDays,
                       notify_enabled = @NotifyEnabled, notify_emails = @emails, notify_company_id = @NotifyCompanyId, renotify_hours = @RenotifyHours,
                       updated_at = now(), updated_by = @by
                where id = 1
                """, new
            {
                i.BackupMaxAgeHours, i.DrillMaxAgeDays, i.OffsiteRequired, i.ErrorSpike24h, i.DiskMinFreePct, i.JobErrorStreak, i.JobRunsKeepDays, i.NotifyEnabled,
                emails, i.NotifyCompanyId, i.RenotifyHours, by = ctx.UserId(),
            });
            await Audit.WriteAsync(conn, null, null, ctx.UserId(), "update", "ops_settings", 1,
                $"sao lưu ≤ {i.BackupMaxAgeHours} giờ; khôi phục thử ≤ {i.DrillMaxAgeDays} ngày; email cảnh báo {(i.NotifyEnabled ? "bật" : "tắt")}");
            return Results.Ok();
        });

        g.MapPost("/settings/test-mail", async (HttpContext ctx, OpsService svc) =>
            Results.Ok(new { recipients = await svc.SendTestAsync(ctx.RequestAborted) }));
    }
}
