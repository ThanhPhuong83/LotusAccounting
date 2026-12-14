using Microsoft.Extensions.Configuration;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Features;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Tests;

/// <summary>Vận hành hệ thống (193): đánh giá sao lưu / khôi phục thử / tác vụ nền / lỗi / ổ đĩa, kế hoạch gửi cảnh báo không lặp, cấu hình, đăng ký tác vụ.</summary>
public class OpsTests
{
    private static readonly DateTime Now = new(2026, 12, 13, 8, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Started = Now.AddDays(-3);

    private static BackupRunRow Backup(double hoursAgo, string status = "ok", string? offsite = "ok", decimal? disk = 50, string kind = "backup", string? msg = null)
        => new() { Kind = kind, Status = status, StartedAt = Now.AddHours(-hoursAgo - 0.1), FinishedAt = Now.AddHours(-hoursAgo), OffsiteStatus = offsite, DiskFreePct = disk, Message = msg };

    private static JobView Job(string key, TimeSpan interval, JobStatusRow? st, bool enabled = true)
        => new(key, "Tác vụ " + key, "", interval, enabled, enabled ? null : "X:Enabled=false", st);

    private static OpsSnapshot Snap(BackupRunRow? last = null, BackupRunRow? ok = null, BackupRunRow? drill = null, IReadOnlyList<JobView>? jobs = null,
        long errors = 0, IReadOnlyList<DiskInfo>? disks = null)
        => new(last, ok, drill, jobs ?? [], errors, disks ?? [], Started);

    private static OpsCheck C(List<OpsCheck> list, string key) => list.Single(c => c.Key == key);

    [Fact]
    public void All_good_is_ok()
    {
        var b = Backup(5);
        var list = OpsRules.Evaluate(Snap(b, b, Backup(24 * 10, kind: "restore_drill"), disks: [new("Ứng dụng", "/opt", 100_000, 50_000)]), new OpsSettings(), Now);
        Assert.All(list, c => Assert.Equal(OpsRules.Ok, c.Level));
        Assert.Contains(list, c => c.Key == "disk:Ứng dụng");
        Assert.Contains("5 giờ trước", C(list, "backup").Message);
    }

    [Fact]
    public void No_backup_is_critical()
    {
        var list = OpsRules.Evaluate(Snap(), new OpsSettings(), Now);
        Assert.Equal(OpsRules.Crit, C(list, "backup").Level);
        Assert.Contains("backup-db.sh", C(list, "backup").Message);
        Assert.DoesNotContain(list, c => c.Key == "offsite");          // chưa có bản nào thì chưa đánh giá chép ngoài
        Assert.Equal(OpsRules.Warn, C(list, "drill").Level);
    }

    [Fact]
    public void Old_backup_exceeds_threshold()
    {
        var b = Backup(27);
        Assert.Equal(OpsRules.Crit, C(OpsRules.Evaluate(Snap(b, b), new OpsSettings(), Now), "backup").Level);
        Assert.Equal(OpsRules.Ok, C(OpsRules.Evaluate(Snap(b, b), new OpsSettings { BackupMaxAgeHours = 48 }, Now), "backup").Level);
    }

    [Fact]
    public void Latest_backup_failed_after_ok_is_critical()
    {
        var ok = Backup(20);
        var bad = Backup(1, status: "error", offsite: null, msg: "Lỗi ở bước pg_dump");
        var c = C(OpsRules.Evaluate(Snap(bad, ok), new OpsSettings(), Now), "backup");
        Assert.Equal(OpsRules.Crit, c.Level);
        Assert.Contains("pg_dump", c.Message);
    }

    [Fact]
    public void Offsite_states()
    {
        var skipped = Backup(2, offsite: "skipped");
        Assert.Equal(OpsRules.Warn, C(OpsRules.Evaluate(Snap(skipped, skipped), new OpsSettings(), Now), "offsite").Level);
        var err = Backup(2, offsite: "error");
        err.OffsiteNote = "rclone: không kết nối được";
        var c = C(OpsRules.Evaluate(Snap(err, err), new OpsSettings(), Now), "offsite");
        Assert.Equal(OpsRules.Crit, c.Level);
        Assert.Contains("rclone", c.Message);
        Assert.DoesNotContain(OpsRules.Evaluate(Snap(skipped, skipped), new OpsSettings { OffsiteRequired = false }, Now), x => x.Key == "offsite");
    }

    [Fact]
    public void Backup_disk_low()
    {
        var b = Backup(2, disk: 7.5m);
        var c = C(OpsRules.Evaluate(Snap(b, b), new OpsSettings(), Now), "disk:backup");
        Assert.Equal(OpsRules.Crit, c.Level);
        Assert.Contains("7,5%", c.Message.Replace('.', ','));
    }

    [Fact]
    public void Drill_states()
    {
        var b = Backup(2);
        Assert.Equal(OpsRules.Warn, C(OpsRules.Evaluate(Snap(b, b, Backup(24 * 91, kind: "restore_drill")), new OpsSettings(), Now), "drill").Level);
        Assert.Equal(OpsRules.Ok, C(OpsRules.Evaluate(Snap(b, b, Backup(24 * 91, kind: "restore_drill")), new OpsSettings { DrillMaxAgeDays = 120 }, Now), "drill").Level);
        var failed = Backup(24, status: "error", kind: "restore_drill", msg: "3 bảng lệch số dòng");
        var c = C(OpsRules.Evaluate(Snap(b, b, failed), new OpsSettings(), Now), "drill");
        Assert.Equal(OpsRules.Crit, c.Level);
        Assert.Contains("3 bảng lệch", c.Message);
    }

    [Fact]
    public void Job_error_streak_escalates()
    {
        var st = new JobStatusRow { Job = "a", LastStatus = "error", LastError = "timeout", ConsecutiveErrors = 2, LastStartedAt = Now.AddMinutes(-1) };
        var jobs = new[] { Job("a", TimeSpan.FromMinutes(15), st) };
        Assert.Equal(OpsRules.Warn, C(OpsRules.Evaluate(Snap(jobs: jobs), new OpsSettings(), Now), "job:a").Level);
        st.ConsecutiveErrors = 3;
        var c = C(OpsRules.Evaluate(Snap(jobs: jobs), new OpsSettings(), Now), "job:a");
        Assert.Equal(OpsRules.Crit, c.Level);
        Assert.Contains("timeout", c.Message);
        Assert.Contains("3 lần", c.Message);
    }

    [Fact]
    public void Job_overdue_and_disabled()
    {
        var late = new JobStatusRow { Job = "a", LastStatus = "ok", LastStartedAt = Now.AddMinutes(-41), LastFinishedAt = Now.AddMinutes(-41) };
        var fine = new JobStatusRow { Job = "b", LastStatus = "ok", LastStartedAt = Now.AddMinutes(-39), LastFinishedAt = Now.AddMinutes(-39) };
        var mon = new JobStatusRow { Job = OpsRules.MonitorJob, LastStatus = "error", LastError = "Gửi email cảnh báo chưa được", ConsecutiveErrors = 5 };
        var jobs = new[] { Job("a", TimeSpan.FromMinutes(15), late), Job("b", TimeSpan.FromMinutes(15), fine), Job("c", TimeSpan.FromMinutes(1), null, enabled: false),
            Job(OpsRules.MonitorJob, TimeSpan.FromMinutes(5), mon) };
        var list = OpsRules.Evaluate(Snap(jobs: jobs), new OpsSettings(), Now);
        Assert.DoesNotContain(list, c => c.Key == "job:" + OpsRules.MonitorJob);   // tác vụ theo dõi không tự đánh giá
        Assert.Equal(OpsRules.Warn, C(list, "job:a").Level);         // 15 phút × 2 + 10 = 40 phút
        Assert.Equal(OpsRules.Ok, C(list, "job:b").Level);
        Assert.DoesNotContain(list, c => c.Key == "job:c");          // tác vụ tắt không cảnh báo
    }

    [Fact]
    public void Job_never_ran_counts_from_app_start()
    {
        var j = Job("a", TimeSpan.FromHours(6), null);
        Assert.False(OpsRules.Overdue(j, Started.AddHours(12), Started));
        Assert.True(OpsRules.Overdue(j, Started.AddHours(12.2), Started));
        // Lần chạy trước khi khởi động lại không tính: đếm từ lúc máy chủ chạy.
        var old = Job("b", TimeSpan.FromMinutes(1), new JobStatusRow { LastStartedAt = Started.AddDays(-10), LastStatus = "ok" });
        Assert.False(OpsRules.Overdue(old, Started.AddMinutes(5), Started));
    }

    [Fact]
    public void Job_stuck_running()
    {
        var st = new JobStatusRow { Job = "a", Running = true, LastStartedAt = Now.AddMinutes(-61) };
        var j = Job("a", TimeSpan.FromMinutes(15), st);
        Assert.True(OpsRules.Stuck(j, Now));
        Assert.False(OpsRules.Overdue(j, Now, Started));
        Assert.Equal(OpsRules.Warn, C(OpsRules.Evaluate(Snap(jobs: [j]), new OpsSettings(), Now), "job:a").Level);
        st.LastStartedAt = Now.AddMinutes(-50);
        Assert.False(OpsRules.Stuck(j, Now));
    }

    [Fact]
    public void Error_spike_and_disk()
    {
        var list = OpsRules.Evaluate(Snap(errors: 20, disks: [new("Tệp đính kèm", "/data", 1000, 50)]), new OpsSettings(), Now);
        Assert.Equal(OpsRules.Warn, C(list, "errors").Level);
        Assert.Equal(OpsRules.Crit, C(list, "disk:Tệp đính kèm").Level);
        Assert.Equal(OpsRules.Ok, C(OpsRules.Evaluate(Snap(errors: 19), new OpsSettings(), Now), "errors").Level);
        Assert.Equal(5.0m, new DiskInfo("x", "/", 1000, 50).FreePct);
        Assert.Equal(100m, new DiskInfo("x", "/", 0, 0).FreePct);
    }

    private static OpsCheck W(string key, string level = OpsRules.Warn) => new(key, "job", level, key, "m");

    [Fact]
    public void Plan_sends_new_alerts_only_once()
    {
        var checks = new[] { W("a"), new OpsCheck("b", "x", OpsRules.Ok, "b", "ok") };
        var p = OpsRules.PlanNotify(checks, [new AlertState("a", OpsRules.Warn, null, null, null, false)], Now, 24);
        Assert.Equal(["a"], p.Alerts.Select(a => a.Key));
        Assert.Empty(p.Resolved);
        // Đã gửi 1 giờ trước → không gửi lại.
        var p2 = OpsRules.PlanNotify(checks, [new AlertState("a", OpsRules.Warn, Now.AddHours(-1), OpsRules.Warn, null, false)], Now, 24);
        Assert.False(p2.Any);
        // Quá 24 giờ → nhắc lại.
        var p3 = OpsRules.PlanNotify(checks, [new AlertState("a", OpsRules.Warn, Now.AddHours(-24), OpsRules.Warn, null, false)], Now, 24);
        Assert.Single(p3.Alerts);
    }

    [Fact]
    public void Plan_escalation_and_resolution()
    {
        // Nâng warn → crit: gửi ngay dù mới gửi.
        var p = OpsRules.PlanNotify([W("a", OpsRules.Crit)], [new AlertState("a", OpsRules.Crit, Now.AddMinutes(-5), OpsRules.Warn, null, false)], Now, 24);
        Assert.Single(p.Alerts);
        // crit → warn: không gửi lại.
        var p1 = OpsRules.PlanNotify([W("a")], [new AlertState("a", OpsRules.Warn, Now.AddMinutes(-5), OpsRules.Crit, null, false)], Now, 24);
        Assert.False(p1.Any);
        // Hết cảnh báo đã từng gửi → báo "đã ổn" một lần; chưa từng gửi → không.
        var stored = new[]
        {
            new AlertState("a", OpsRules.Warn, Now.AddHours(-2), OpsRules.Warn, Now, false),
            new AlertState("b", OpsRules.Warn, null, null, Now, false),
            new AlertState("c", OpsRules.Warn, Now.AddHours(-2), OpsRules.Warn, Now, true),
        };
        var p2 = OpsRules.PlanNotify([], stored, Now, 24);
        Assert.Equal(["a"], p2.Resolved);
        Assert.Empty(p2.Alerts);
        // Đã ổn rồi lại lỗi → gửi như mới.
        var p3 = OpsRules.PlanNotify([W("a")], [new AlertState("a", OpsRules.Warn, Now.AddHours(-1), OpsRules.Warn, Now.AddMinutes(-30), false)], Now, 24);
        Assert.Single(p3.Alerts);
    }

    [Fact]
    public void Subject_text()
    {
        Assert.Equal("[ERP] Cảnh báo vận hành: 1 nghiêm trọng, 2 cần xem", OpsRules.Subject([W("a", OpsRules.Crit), W("b"), W("c")], 0));
        Assert.Equal("[ERP] Cảnh báo vận hành: 1 cần xem", OpsRules.Subject([W("b")], 3));
        Assert.Equal("[ERP] Vận hành: 2 cảnh báo đã ổn trở lại", OpsRules.Subject([], 2));
    }

    [Fact]
    public void Settings_validation()
    {
        static OpsSettingsInput I(int backup = 26, int drill = 90, int spike = 20, int disk = 10, int streak = 3, int keep = 90, string? emails = "", int renotify = 24)
            => new(backup, drill, true, spike, disk, streak, keep, true, emails, null, renotify);
        Assert.Null(OpsRules.Validate(I()));
        Assert.NotNull(OpsRules.Validate(I(backup: 0)));
        Assert.NotNull(OpsRules.Validate(I(backup: 721)));
        Assert.NotNull(OpsRules.Validate(I(drill: 0)));
        Assert.NotNull(OpsRules.Validate(I(spike: 0)));
        Assert.NotNull(OpsRules.Validate(I(disk: 0)));
        Assert.NotNull(OpsRules.Validate(I(disk: 91)));
        Assert.NotNull(OpsRules.Validate(I(streak: 0)));
        Assert.NotNull(OpsRules.Validate(I(keep: 0)));
        Assert.NotNull(OpsRules.Validate(I(renotify: 0)));
        Assert.NotNull(OpsRules.Validate(I(emails: "khong-phai-email")));
        Assert.Null(OpsRules.Validate(I(emails: "it@congty.vn; ketoan@congty.vn")));
    }

    [Fact]
    public void Formatting_helpers()
    {
        Assert.Equal("15 giây", OpsRules.Interval(TimeSpan.FromSeconds(15)));
        Assert.Equal("15 phút", OpsRules.Interval(TimeSpan.FromMinutes(15)));
        Assert.Equal("6 giờ", OpsRules.Interval(TimeSpan.FromHours(6)));
        Assert.Equal("90 phút", OpsRules.Interval(TimeSpan.FromMinutes(90)));
        Assert.Equal("vừa xong", OpsRules.Ago(Now.AddSeconds(-20), Now));
        Assert.Equal("3 ngày trước", OpsRules.Ago(Now.AddDays(-3), Now));
        Assert.Equal("512 B", OpsRules.Size(512));
        Assert.Equal("2 MB", OpsRules.Size(2 * 1024 * 1024));
    }

    [Fact]
    public void Registry_keeps_config_keys_and_intervals()
    {
        var cfg = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Intra:Enabled"] = "false", ["EInvoiceSync:IntervalSeconds"] = "10", ["DebtReminders:IntervalMinutes"] = "120", ["Reminders:Enabled"] = "false",
        }).Build();
        var reg = new JobRegistry(cfg, new AttachmentStore((string?)null));
        Assert.Equal(reg.All.Count, reg.All.Select(j => j.Key).Distinct().Count());
        Assert.False(reg.Get("intra")!.Enabled);
        Assert.Equal("Intra:Enabled=false", reg.Get("intra")!.DisabledReason);
        Assert.Equal(TimeSpan.FromSeconds(600), reg.Get("einvoice-sync")!.Interval);     // dưới 30 giây → mặc định
        Assert.Equal(TimeSpan.FromMinutes(120), reg.Get("debt-reminders")!.Interval);
        Assert.False(reg.Get("debt-reminders")!.Enabled);                                // Reminders:Enabled=false tắt cả nhắc nợ
        Assert.False(reg.Get("crm-reminders")!.Enabled);
        Assert.False(reg.Get("attachment-sweep")!.Enabled);                              // tệp trong CSDL: không cần dọn
        Assert.True(reg.Get("ops-monitor")!.Enabled);
        Assert.True(reg.Get("report-export-purge")!.Enabled);
        Assert.True(reg.Get("error-notify")!.QuietErrors);
        // Tên logger giữ như tiến trình cũ — nhật ký lỗi gom theo tên này.
        Assert.Equal("ScarletSails.Erp.Api.Features.EInvoiceSyncWorker", reg.Get("einvoice-sync")!.LoggerCategory);
        Assert.Contains("ScarletSails.Erp.Api.Features.ErrorLogWorker", ErrorLogLoggerProvider.Excluded);
        Assert.Equal(reg.Get("error-notify")!.LoggerCategory, "ScarletSails.Erp.Api.Features.ErrorLogWorker");
    }

    [Fact]
    public void Report_export_options_and_file_name()
    {
        var def = ReportExportOptions.From(new ConfigurationBuilder().Build());
        Assert.Equal(new ReportExportOptions(1, 24, 30, 3, 5_000_000, 20, 10_000, 50), def);
        var cfg = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ReportExport:Workers"] = "0", ["ReportExport:KeepHours"] = "72", ["ReportExport:TimeoutMinutes"] = "0", ["ReportExport:MaxActivePerUser"] = "abc",
            ["ReportExport:CsvMaxRows"] = "100", ["ReportExport:CsvZipAboveMB"] = "0", ["ReportExport:PdfRowsPerFile"] = "20000", ["ReportExport:PdfMaxFiles"] = "5",
        }).Build();
        Assert.Equal(new ReportExportOptions(0, 72, 30, 3, 100, 0, 10_000, 5), ReportExportOptions.From(cfg));   // PDF tối đa 10.000 dòng mỗi tệp        // 0 = tắt xuất nền; ngoài khoảng / sai → mặc định
        Assert.Equal(1, ReportExportOptions.From(new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["ReportExport:Workers"] = "99" }).Build()).Workers);
        Assert.Equal("Doanh số 2026-01-01_2026-12-31", ReportExportRules.FileName("  Doanh số 2026-01-01_2026-12-31 ", "X"));
        Assert.Equal("Doanh số phân tích", ReportExportRules.FileName(null, "Doanh số phân tích"));
        Assert.Equal("ab", ReportExportRules.FileName("a/b", "X").Replace("\\", ""));
        Assert.Equal("bao-cao", ReportExportRules.FileName("///", ""));
        Assert.Equal(150, ReportExportRules.FileName(new string('x', 400), "X").Length);
    }

    [Fact]
    public void Report_export_pdf_parts_and_format()
    {
        Assert.Equal([(0, 10_000), (10_000, 10_000), (20_000, 5)], ReportExportRules.Parts(20_005, 10_000));
        Assert.Equal([(0, 3)], ReportExportRules.Parts(3, 10_000));
        Assert.Equal([(0, 0)], ReportExportRules.Parts(0, 10_000));
        Assert.Equal([(0, 10_000)], ReportExportRules.Parts(10_000, 10_000));
        Assert.Equal("Doanh số - phần 03 của 12", ReportExportRules.PartName("Doanh số", 2, 12));
        Assert.Equal("X - phần 1 của 3", ReportExportRules.PartName("X", 0, 3));
        Assert.Equal("Từ 01/01 · Phần 1 / 3 — dòng 1 – 10.000 / 20.005 (TỔNG CỘNG ở phần cuối)",
            ReportExportRules.PartSubtitle("Từ 01/01", 0, 3, 0, 10_000, 20_005));
        Assert.Equal("Phần 3 / 3 — dòng 20.001 – 20.005 / 20.005", ReportExportRules.PartSubtitle(null, 2, 3, 20_000, 5, 20_005));
        static System.Text.Json.JsonElement B(string json) => System.Text.Json.JsonDocument.Parse(json).RootElement;
        Assert.Equal("xlsx", ReportExportRules.Format(B("{}")));
        Assert.Equal("xlsx", ReportExportRules.Format(B("""{"format":null}""")));
        Assert.Equal("pdf", ReportExportRules.Format(B("""{"format":"pdf"}""")));
        Assert.Throws<ErpException>(() => ReportExportRules.Format(B("""{"format":"doc"}""")));
        Assert.Throws<ErpException>(() => ReportExportRules.Format(B("""{"format":1}""")));
    }
}
