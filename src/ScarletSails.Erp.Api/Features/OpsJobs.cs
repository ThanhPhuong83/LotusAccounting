using System.Collections.Concurrent;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Một tác vụ nền (193). Bật / chu kỳ theo cấu hình máy chủ như trước (giữ nguyên khoá cấu hình); màn hình tạm dừng / đặt chu kỳ riêng (213, JobControl). LogEveryRun = false: chỉ ghi lịch sử lần có việc / lỗi / chạy tay
/// (tác vụ chạy dày). LoggerCategory: tên logger khi lỗi — nhật ký lỗi gom theo tên này. QuietErrors: lỗi ghi mức Warning (tác vụ của chính nhật ký lỗi).
/// </summary>
public sealed record JobDef(string Key, string Label, string Description, TimeSpan Interval, TimeSpan StartDelay, bool Enabled, string? DisabledReason,
    bool LogEveryRun, string LoggerCategory, Func<IServiceProvider, CancellationToken, Task<JobResult>> Work, bool QuietErrors = false);

public sealed class JobRegistry
{
    public IReadOnlyList<JobDef> All { get; }

    public JobDef? Get(string key) => All.FirstOrDefault(j => j.Key == key);

    public JobRegistry(IConfiguration cfg, AttachmentStore store)
    {
        static bool Off(IConfiguration c, string k) => string.Equals(c[k], "false", StringComparison.OrdinalIgnoreCase);
        static int Int(IConfiguration c, string k, int def, int min) => int.TryParse(c[k], out var v) && v >= min ? v : def;
        const string NS = "ScarletSails.Erp.Api.Features.";

        var reminders = !Off(cfg, "Reminders:Enabled");
        var eSync = TimeSpan.FromSeconds(Int(cfg, "EInvoiceSync:IntervalSeconds", 600, 30));
        All =
        [
            new("intra", "Giao dịch nội bộ", "Lập phiếu đối ứng cho đơn vị có quan hệ nội bộ (hàng đợi intra_queue).",
                TimeSpan.FromSeconds(Int(cfg, "Intra:IntervalSeconds", 15, 1)), TimeSpan.Zero, !Off(cfg, "Intra:Enabled"), "Intra:Enabled=false", false, NS + "IntraWorker",
                async (sp, ct) =>
                {
                    var n = await sp.GetRequiredService<IntraService>().ProcessQueueAsync(ct: ct);
                    return new(n, n > 0 ? $"Đã xử lý {n} chứng từ." : null);
                }),
            new("einvoice-sync", "Đồng bộ hoá đơn điện tử", "Tra kết quả cấp mã, tải tệp, trạng thái thanh toán cho đơn vị bật tự đồng bộ.",
                eSync, eSync, !Off(cfg, "EInvoiceSync:Enabled"), "EInvoiceSync:Enabled=false", false, NS + "EInvoiceSyncWorker",
                async (sp, ct) =>
                {
                    var svc = sp.GetRequiredService<EInvoiceService>();
                    var log = sp.GetRequiredService<ILoggerFactory>().CreateLogger(NS + "EInvoiceSyncWorker");
                    int items = 0, errors = 0;
                    string? firstError = null;
                    var parts = new List<string>();
                    foreach (var companyId in await svc.AutoSyncCompaniesAsync(ct))
                    {
                        try
                        {
                            var r = await svc.SyncCompanyAsync(companyId, null, false, ct);
                            var n = r.Refreshed + r.Files + r.Paid + r.Unpaid;
                            items += n;
                            // Lỗi tra từng hoá đơn là lỗi nghiệp vụ (xem ở Danh sách hoá đơn lỗi) — không tính tác vụ lỗi.
                            if (n + r.Errors > 0) parts.Add($"đơn vị {companyId}: tra {r.Refreshed} (có mã {r.Accepted}), tệp {r.Files}, thanh toán {r.Paid} / bỏ {r.Unpaid}, lỗi {r.Errors}");
                        }
                        catch (Exception ex) when (ex is not OperationCanceledException)
                        {
                            errors++;
                            firstError ??= $"đơn vị {companyId}: {ex.Message}";
                            log.LogError(ex, "HĐĐT đơn vị {Company}: lỗi đồng bộ.", companyId);
                        }
                    }
                    return new(items, parts.Count > 0 ? string.Join("; ", parts) : null, errors, firstError);
                }),
            new("recurring-vouchers", "Tự lập chứng từ định kỳ", "Lập chứng từ định kỳ đến hạn (mẫu bật tự lập).",
                TimeSpan.FromMinutes(Int(cfg, "RecurringVouchers:IntervalMinutes", 60, 1)), TimeSpan.FromSeconds(Int(cfg, "RecurringVouchers:StartDelaySeconds", 90, 0)),
                !Off(cfg, "RecurringVouchers:Enabled"), "RecurringVouchers:Enabled=false", true, NS + "RecurringVoucherWorker",
                async (sp, ct) =>
                {
                    var n = await sp.GetRequiredService<RecurringVoucherService>().RunAsync(ct);
                    return new(n, n > 0 ? $"Đã tự lập {n} chứng từ." : null);
                }),
            new("crm-reminders", "Nhắc việc CRM", "Gửi thư nhắc việc / lịch hẹn CRM đến hạn.",
                TimeSpan.FromMinutes(Int(cfg, "Reminders:IntervalMinutes", 15, 1)), TimeSpan.FromMinutes(1), reminders, "Reminders:Enabled=false", false, NS + "CrmReminderWorker",
                async (sp, ct) =>
                {
                    var n = await sp.GetRequiredService<CrmReminderService>().RunAsync(null, ct);
                    return new(n, n > 0 ? $"Đã gửi {n} thư nhắc việc." : null);
                }),
            new("debt-reminders", "Nhắc nợ quá hạn", "Gửi thư nhắc khách hàng nợ quá hạn (đơn vị bật nhắc nợ).",
                TimeSpan.FromMinutes(Int(cfg, "DebtReminders:IntervalMinutes", 360, 1)), TimeSpan.FromMinutes(2), reminders, "Reminders:Enabled=false", true, NS + "DebtReminderWorker",
                async (sp, ct) =>
                {
                    var n = await sp.GetRequiredService<DebtReminderService>().RunAsync(null, ct);
                    return new(n, n > 0 ? $"Đã gửi {n} thư nhắc nợ." : null);
                }),
            new("approval-reminders", "Nhắc duyệt quá hạn", "Gửi thư nhắc người duyệt khi lần gửi duyệt chờ quá số giờ đơn vị đặt; báo lên người được chọn.",
                TimeSpan.FromMinutes(Int(cfg, "ApprovalReminders:IntervalMinutes", 15, 1)), TimeSpan.FromMinutes(3), reminders, "Reminders:Enabled=false", false, NS + "ApprovalReminderWorker",
                async (sp, ct) =>
                {
                    var r = await sp.GetRequiredService<ApprovalReminderService>().RunAsync(null, DateTime.UtcNow, false, ct);
                    var n = r.Sent + r.Escalated;
                    return new(n, n + r.Failed + r.Skipped > 0 ? $"Nhắc {r.Sent}, báo lên {r.Escalated}, lỗi {r.Failed}, bỏ qua {r.Skipped}." : null);
                }),
            new("webhooks", "Gửi webhook", "Lập lần gửi từ nhật ký thay đổi cho webhook đang bật, gửi / thử lại; dọn lần gửi và nhật ký gọi API quá số ngày giữ (Webhooks:KeepDays).",
                TimeSpan.FromSeconds(Int(cfg, "Webhooks:IntervalSeconds", 30, 5)), TimeSpan.FromSeconds(45), !Off(cfg, "Webhooks:Enabled"), "Webhooks:Enabled=false", false, NS + "WebhookWorker",
                async (sp, ct) => await sp.GetRequiredService<WebhookService>().RunAsync(ct)),
            new("todo-digest", "Email việc cần làm", "Gửi email tổng hợp việc cần làm theo giờ người dùng chọn.",
                TimeSpan.FromMinutes(Int(cfg, "TodoDigest:IntervalMinutes", 15, 1)), TimeSpan.FromSeconds(Int(cfg, "TodoDigest:StartDelaySeconds", 120, 0)),
                !Off(cfg, "TodoDigest:Enabled"), "TodoDigest:Enabled=false", false, NS + "TodoDigestWorker",
                async (sp, ct) =>
                {
                    var n = await sp.GetRequiredService<TodoDigestService>().RunAsync(DateTime.UtcNow, ct);
                    return new(n, n > 0 ? $"Đã gửi {n} email." : null);
                }),
            new("change-log-purge", "Dọn nhật ký thay đổi", "Xoá nhật ký thay đổi quá số năm giữ.",
                TimeSpan.FromHours(6), TimeSpan.FromMinutes(2), !Off(cfg, "ChangeLog:PurgeEnabled"), "ChangeLog:PurgeEnabled=false", true, NS + "ChangeLogPurgeWorker",
                async (sp, ct) =>
                {
                    await using var conn = await sp.GetRequiredService<Db>().OpenAsync(ct);
                    var n = (int)Math.Min(int.MaxValue, await ChangeLogEndpoints.PurgeAsync(conn, ct));
                    return new(n, n > 0 ? $"Đã xoá {n} dòng quá hạn." : null);
                }),
            new("error-notify", "Email báo lỗi hệ thống", "Gửi thư tổng hợp nhóm lỗi mới cho quản trị (theo cấu hình Nhật ký lỗi hệ thống).",
                TimeSpan.FromMinutes(1), TimeSpan.FromSeconds(30), true, null, false, NS + "ErrorLogWorker",
                async (sp, ct) =>
                {
                    var n = await sp.GetRequiredService<ErrorLogService>().NotifyAsync(ct);
                    return new(n, n > 0 ? $"Đã báo {n} nhóm lỗi." : null);
                }, QuietErrors: true),
            new("scrape-alerts", "Email cảnh báo quét dữ liệu", "Gửi thư tổng hợp các dấu hiệu quét / kéo dữ liệu mới (vượt tốc độ, đọc bất thường, vượt hạn mức xuất) cho người nhận cảnh báo hệ thống.",
                TimeSpan.FromMinutes(1), TimeSpan.FromSeconds(40), true, null, false, NS + "ScrapeGuard",
                async (sp, ct) =>
                {
                    var n = await sp.GetRequiredService<ScrapeGuard>().NotifyAsync(ct);
                    return new(n, n > 0 ? $"Đã báo {n} sự kiện." : null);
                }, QuietErrors: true),
            new("error-purge", "Dọn nhật ký lỗi", "Xoá lần lỗi quá số ngày giữ; mỗi nhóm giữ tối đa 500 lần gần nhất.",
                TimeSpan.FromHours(6), TimeSpan.FromMinutes(3), !Off(cfg, "ErrorLog:PurgeEnabled"), "ErrorLog:PurgeEnabled=false", true, NS + "ErrorLogWorker",
                async (sp, ct) =>
                {
                    var n = (int)Math.Min(int.MaxValue, await sp.GetRequiredService<ErrorLogService>().PurgeAsync(ct));
                    return new(n, n > 0 ? $"Đã xoá {n} dòng quá hạn." : null);
                }, QuietErrors: true),
            new("attachment-sweep", "Dọn tệp đính kèm", "Xoá tệp trong thư mục / kho lưu ngoài không còn chứng từ nào dùng (sau 1 ngày).",
                TimeSpan.FromHours(6), TimeSpan.FromMinutes(10), store.External, "Attachments:Store=db (tệp nằm trong CSDL)", true, "ScarletSails.Erp.Api.Infrastructure.AttachmentSweepWorker",
                async (sp, ct) =>
                {
                    var n = await sp.GetRequiredService<AttachmentStore>().SweepAsync(sp.GetRequiredService<Db>(), TimeSpan.FromDays(1), ct);
                    return new(n, n > 0 ? $"Đã xoá {n} tệp không còn dùng." : null);
                }),
            new("report-export-purge", "Dọn tệp xuất nền", "Báo lỗi việc xuất nền chạy quá thời gian; xoá tệp xuất nền quá số giờ giữ (ReportExport:KeepHours).",
                TimeSpan.FromMinutes(30), TimeSpan.FromMinutes(4), true, null, false, NS + "ReportExportWorker",
                async (sp, ct) => await ReportExportWorker.PurgeAsync(sp.GetRequiredService<Db>(), ReportExportOptions.From(cfg), ct)),
            new("report-schedules", "Gửi báo cáo hẹn giờ", "Gửi email các báo cáo phân tích hẹn giờ đến hạn (bằng quyền của người lập lịch).",
                TimeSpan.FromMinutes(1), TimeSpan.FromSeconds(40), !Off(cfg, "ReportSchedule:Enabled"), "ReportSchedule:Enabled=false", false, NS + "ReportSchedule",
                async (sp, ct) => await sp.GetRequiredService<ReportScheduleService>().RunDueAsync(ct)),
            new("ai-schedules", "Lịch hỏi trợ lý AI", "Chạy các lịch hỏi trợ lý đến hạn bằng quyền của người lập lịch (chỉ đọc số liệu + tạo đề xuất chờ duyệt).",
                TimeSpan.FromMinutes(1), TimeSpan.FromSeconds(50), !Off(cfg, "AiSchedule:Enabled"), "AiSchedule:Enabled=false", false, NS + "AiScheduleService",
                async (sp, ct) => await sp.GetRequiredService<AiScheduleService>().RunDueAsync(ct)),
            new("agents", "Agent tự động", "Chạy các agent đến hạn của từng đơn vị bằng quyền của người chịu quyền (lấy hoá đơn từ hộp thư…).",
                TimeSpan.FromMinutes(1), TimeSpan.FromSeconds(35), !Off(cfg, "Agents:Enabled"), "Agents:Enabled=false", false, NS + "AgentService",
                async (sp, ct) => await sp.GetRequiredService<AgentService>().RunDueAsync(ct)),
            new("crm-care-rules", "Quy tắc chăm sóc khách hàng", "Tạo việc chăm sóc theo các quy tắc đang dùng (không mua N ngày, sau hoá đơn, sinh nhật, sau phiếu yêu cầu, hợp đồng sắp hết hạn).",
                TimeSpan.FromMinutes(Int(cfg, "CrmCare:IntervalMinutes", 60, 5)), TimeSpan.FromMinutes(3), !Off(cfg, "CrmCare:Enabled"), "CrmCare:Enabled=false", false, NS + "CrmCareService",
                async (sp, ct) => await sp.GetRequiredService<CrmCareService>().RunDueAsync(ct)),
            new("crm-campaigns", "Gửi chiến dịch email / SMS", "Gửi theo lượt các chiến dịch quảng cáo đang gửi: chỉ người đã đồng ý, đúng khung giờ SMS và số tin / thư tối đa trong 24 giờ.",
                TimeSpan.FromMinutes(1), TimeSpan.FromSeconds(55), !Off(cfg, "CrmCampaign:Enabled"), "CrmCampaign:Enabled=false", false, NS + "CrmCampaignService",
                async (sp, ct) => await sp.GetRequiredService<CrmCampaignService>().RunDueAsync(ct)),
            new("report-usage-purge", "Dọn nhật ký xem / xuất báo cáo", "Xoá nhật ký xem / xuất báo cáo quá số tháng giữ (Phân quyền báo cáo › Nhật ký; 0 = giữ mãi).",
                TimeSpan.FromHours(6), TimeSpan.FromMinutes(5), true, null, true, NS + "ReportUsagePurge",
                async (sp, ct) =>
                {
                    await using var conn = await sp.GetRequiredService<Db>().OpenAsync(ct);
                    var n = (int)Math.Min(int.MaxValue, await ReportCenterEndpoints.PurgeUsageAsync(conn, ct));
                    return new(n, n > 0 ? $"Đã xoá {n} dòng quá hạn." : null);
                }),
            new("import-purge", "Dọn tệp nhập dữ liệu", "Xoá tệp gốc của lịch sử nhập quá số ngày giữ (và dòng lịch sử quá hạn nếu có cấu hình).",
                TimeSpan.FromHours(6), TimeSpan.FromMinutes(3), true, null, true, NS + "ImportPurge",
                async (sp, ct) => await sp.GetRequiredService<ImportHistoryService>().PurgeAsync(ct)),
            new("dms-retention", "Dọn vị trí, ảnh ghé điểm bán", "Xoá ảnh lần ghé và toạ độ vào / ra điểm quá thời hạn lưu đơn vị đặt ở Thiết lập bán hàng hiện trường (trống = giữ mãi).",
                TimeSpan.FromHours(6), TimeSpan.FromMinutes(7), true, null, true, NS + "DmsRetention",
                async (sp, ct) =>
                {
                    var n = await DmsStore.PurgeAsync(sp.GetRequiredService<Db>(), ct);
                    return new(n, n > 0 ? $"Đã dọn {n} lần ghé / đề xuất quá hạn lưu." : null);
                }),
            new("shift-replan", "Xếp lại giờ, ca theo tiến độ xưởng", "Đơn vị đặt tự động xếp lại: khi trạm bắt đầu / kết thúc việc, báo cáo công đoạn, công đoạn hoặc lệnh đổi tình trạng thì xếp lại giờ, ca.",
                TimeSpan.FromSeconds(Int(cfg, "ShiftReplan:IntervalSeconds", 60, 15)), TimeSpan.FromSeconds(Int(cfg, "ShiftReplan:StartDelaySeconds", 60, 0)), !Off(cfg, "ShiftReplan:Enabled"),
                "ShiftReplan:Enabled=false", false, NS + "ShiftPlanStore",
                async (sp, ct) =>
                {
                    var n = await ShiftPlanStore.ReplanDueAsync(sp.GetRequiredService<Db>(), ct);
                    return new(n, n > 0 ? $"Đã xếp lại giờ, ca cho {n} đơn vị." : null);
                }),
            new(OpsRules.MonitorJob, "Theo dõi vận hành", "Kiểm tra sao lưu, khôi phục thử, tác vụ nền, lỗi, ổ đĩa; gửi email cảnh báo; dọn lịch sử tác vụ cũ.",
                TimeSpan.FromMinutes(Int(cfg, "Ops:CheckIntervalMinutes", 5, 1)), TimeSpan.FromSeconds(45), !Off(cfg, "Ops:MonitorEnabled"), "Ops:MonitorEnabled=false", false,
                NS + "OpsMonitor",
                async (sp, ct) => await sp.GetRequiredService<OpsService>().CheckAsync(ct), QuietErrors: true),
        ];
    }
}

/// <summary>Chạy một tác vụ: không chạy chồng (lịch + chạy tay), ghi job_status mỗi lần, job_runs theo LogEveryRun; lỗi → log (nhật ký lỗi tự ghi).</summary>
public sealed class JobRunner(Db db, IServiceProvider sp, ILoggerFactory lf, IHostApplicationLifetime life)
{
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _gates = new();

    public bool IsRunning(string key) => _gates.TryGetValue(key, out var g) && g.CurrentCount == 0;

    /// <summary>Chạy tay ở nền (không giữ yêu cầu HTTP). false = tác vụ đang chạy.</summary>
    public bool StartManual(JobDef def, int userId)
    {
        var gate = _gates.GetOrAdd(def.Key, _ => new SemaphoreSlim(1, 1));
        if (!gate.Wait(0)) return false;
        // Không mang HttpContext / phiên người dùng sang luồng nền (giống chạy theo lịch).
        using (ExecutionContext.SuppressFlow())
            _ = Task.Run(async () =>
            {
                try { await ExecuteAsync(def, "manual", userId, life.ApplicationStopping); }
                catch (OperationCanceledException) { }
                finally { gate.Release(); }
            });
        return true;
    }

    /// <summary>Chạy tay và chờ xong (nút Kiểm tra ngay). false = tác vụ đang chạy.</summary>
    public async Task<bool> RunManualAsync(JobDef def, int userId, CancellationToken ct)
    {
        var gate = _gates.GetOrAdd(def.Key, _ => new SemaphoreSlim(1, 1));
        if (!await gate.WaitAsync(0, ct)) return false;
        try { await ExecuteAsync(def, "manual", userId, ct); }
        finally { gate.Release(); }
        return true;
    }

    /// <summary>Chạy theo lịch; tác vụ đang chạy tay thì bỏ lượt này.</summary>
    public async Task RunScheduledAsync(JobDef def, CancellationToken ct)
    {
        var gate = _gates.GetOrAdd(def.Key, _ => new SemaphoreSlim(1, 1));
        if (!await gate.WaitAsync(0, ct)) return;
        try { await ExecuteAsync(def, "schedule", null, ct); }
        finally { gate.Release(); }
    }

    private async Task ExecuteAsync(JobDef def, string trigger, int? userId, CancellationToken ct)
    {
        var log = lf.CreateLogger(def.LoggerCategory);
        var started = DateTime.UtcNow;
        await SafeAsync(log, conn => conn.ExecuteAsync("""
            insert into job_status (job, last_started_at, running) values (@Key, @started, true)
            on conflict (job) do update set last_started_at = @started, running = true
            """, new { def.Key, started }));
        JobResult? result = null;
        Exception? error = null;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            result = await def.Work(sp, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            await SafeAsync(log, conn => conn.ExecuteAsync("update job_status set running = false where job = @Key", new { def.Key }));
            throw;
        }
        catch (Exception ex)
        {
            error = ex;
            if (def.QuietErrors) log.LogWarning(ex, "{Job}: lỗi.", def.Label);
            else log.LogError(ex, "{Job}: lỗi.", def.Label);
        }
        sw.Stop();
        var failed = error is not null || result?.Errors > 0;
        var status = failed ? "error" : "ok";
        var items = result?.Items ?? 0;
        var errText = error is not null ? ErrorRules.Cut(error.Message, 2000) : failed ? ErrorRules.Cut(result!.ErrorText ?? $"{result.Errors} việc lỗi", 2000) : null;
        var message = result?.Message is { } m ? ErrorRules.Cut(m, 2000) : null;
        var keepRun = def.LogEveryRun || trigger == "manual" || failed || items > 0;
        await SafeAsync(log, async conn =>
        {
            await conn.ExecuteAsync("""
                update job_status set last_finished_at = now(), last_status = @status, last_items = @items, last_message = @message, running = false,
                       last_error = case when @failed then @errText else last_error end,
                       last_ok_at = case when @failed then last_ok_at else now() end,
                       last_error_at = case when @failed then now() else last_error_at end,
                       consecutive_errors = case when @failed then consecutive_errors + 1 else 0 end,
                       runs_total = runs_total + 1
                where job = @Key
                """, new { def.Key, status, items, message, failed, errText });
            if (keepRun)
                await conn.ExecuteAsync("""
                    insert into job_runs (job, started_at, finished_at, duration_ms, status, items, message, error, trigger, user_id)
                    values (@Key, @started, now(), @ms, @status, @items, @message, @errText, @trigger, @userId)
                    """, new { def.Key, started, ms = sw.ElapsedMilliseconds, status, items, message, errText, trigger, userId });
        });
    }

    private async Task SafeAsync(ILogger log, Func<System.Data.IDbConnection, Task> f)
    {
        try
        {
            await using var conn = await db.OpenAsync();
            await f(conn);
        }
        catch (Exception ex)
        {
            // Không ghi được trạng thái (CSDL đang khởi động / mất kết nối) — không làm hỏng tác vụ.
            log.LogWarning(ex, "Không ghi được trạng thái tác vụ nền.");
        }
    }

    /// <summary>Lúc khởi động: tác vụ đang chạy dở khi máy chủ dừng → ghi lỗi "dừng giữa chừng".</summary>
    public static async Task RecoverAsync(Db db)
    {
        await using var conn = await db.OpenAsync();
        await conn.ExecuteAsync("""
            insert into job_runs (job, started_at, finished_at, duration_ms, status, error, trigger)
            select job, last_started_at, now(), 0, 'error', 'Dừng giữa chừng do máy chủ dừng / khởi động lại.', 'schedule' from job_status where running;
            update job_status set running = false where running;
            """);
    }
}

/// <summary>Điều khiển tác vụ nền đặt trên màn hình (213): tạm dừng / chu kỳ riêng. Đọc lại từ CSDL tối đa mỗi phút (nhiều máy chủ dùng chung CSDL);
/// đổi trên máy chủ này áp dụng ngay (đánh thức vòng lặp của tác vụ).</summary>
public sealed class JobControl(Db db, ILogger<JobControl> log)
{
    public sealed class Row
    {
        public string Job { get; set; } = "";
        public bool Paused { get; set; }
        public int? IntervalSeconds { get; set; }
        public string? Note { get; set; }
        public DateTime UpdatedAt { get; set; }
        public int? UpdatedBy { get; set; }
        public string? UpdatedByName { get; set; }
    }

    private static readonly TimeSpan RefreshEvery = TimeSpan.FromMinutes(1);
    private volatile Dictionary<string, Row> _rows = new();
    private DateTime _loadedAt = DateTime.MinValue;
    private readonly SemaphoreSlim _loadGate = new(1, 1);
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _wake = new();

    public Row? Get(string key) => _rows.GetValueOrDefault(key);
    public bool Paused(string key) => Get(key)?.Paused == true;
    public TimeSpan Interval(JobDef def) => JobControlRules.Effective(def.Interval, Get(def.Key)?.IntervalSeconds);

    public Task RefreshAsync(bool force, CancellationToken ct = default) => RefreshAsync(null, force, ct);

    /// <summary>Nạp lại điều khiển; <paramref name="held"/> là kết nối người gọi đang giữ (không mở thêm kết nối thứ hai).</summary>
    public async Task RefreshAsync(System.Data.IDbConnection? held, bool force, CancellationToken ct = default)
    {
        if (!force && DateTime.UtcNow - _loadedAt < RefreshEvery) return;
        await _loadGate.WaitAsync(ct);
        try
        {
            if (!force && DateTime.UtcNow - _loadedAt < RefreshEvery) return;
            await using var own = held is null ? await db.OpenAsync(ct) : null;
            var conn = held ?? own!;
            var rows = await conn.QueryAsync<Row>("""
                select o.job as "Job", o.paused as "Paused", o.interval_seconds as "IntervalSeconds", o.note as "Note", o.updated_at as "UpdatedAt",
                       o.updated_by as "UpdatedBy", u.username as "UpdatedByName"
                from job_overrides o left join users u on u.id = o.updated_by
                """);
            var old = _rows;
            _rows = rows.ToDictionary(r => r.Job);
            _loadedAt = DateTime.UtcNow;
            // Thay đổi từ máy chủ khác: đánh thức tác vụ có điều khiển khác trước.
            foreach (var k in old.Keys.Union(_rows.Keys))
                if (!Same(old.GetValueOrDefault(k), _rows.GetValueOrDefault(k))) Wake(k);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "Không đọc được điều khiển tác vụ nền — giữ điều khiển cũ.");
            _loadedAt = DateTime.UtcNow;
        }
        finally
        {
            _loadGate.Release();
        }
    }

    private static bool Same(Row? a, Row? b) => a?.Paused == b?.Paused && a?.IntervalSeconds == b?.IntervalSeconds;

    public void Wake(string key)
    {
        var w = _wake.GetOrAdd(key, _ => new SemaphoreSlim(0));
        if (w.CurrentCount == 0) w.Release();
    }

    /// <summary>Chờ tới lượt chạy kế của tác vụ: tính lại sau mỗi lần đánh thức / mỗi phút (đổi chu kỳ, tạm dừng / bỏ tạm dừng áp dụng ngay).</summary>
    public async Task WaitTurnAsync(JobDef def, DateTime lastRunUtc, CancellationToken ct)
    {
        var w = _wake.GetOrAdd(def.Key, _ => new SemaphoreSlim(0));
        var wasPaused = false;
        while (true)
        {
            await RefreshAsync(false, ct);
            var paused = Paused(def.Key);
            // Bị tạm dừng trong lúc chờ rồi bỏ tạm dừng → chạy ngay (không đợi hết chu kỳ cũ).
            if (wasPaused && !paused) return;
            wasPaused |= paused;
            var left = JobControlRules.Remaining(lastRunUtc, Interval(def), paused, DateTime.UtcNow);
            if (left == TimeSpan.Zero) return;
            var wait = left is TimeSpan l && l < RefreshEvery ? l : RefreshEvery;
            await w.WaitAsync(wait, ct);
        }
    }
}

/// <summary>Lập lịch mọi tác vụ đang bật: mỗi tác vụ một vòng lặp (chờ khởi động → chạy → chờ chu kỳ).</summary>
public sealed class JobScheduler(JobRegistry registry, JobRunner runner, JobControl control) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken)
        => Task.WhenAll(registry.All.Where(j => j.Enabled).Select(j => LoopAsync(j, stoppingToken)));

    private async Task LoopAsync(JobDef job, CancellationToken ct)
    {
        try
        {
            await Task.Delay(job.StartDelay, ct);
            await control.RefreshAsync(true, ct);
            while (!ct.IsCancellationRequested)
            {
                // Tạm dừng trên màn hình: không chạy theo lịch (chạy tay vẫn được); bỏ tạm dừng → chạy ngay.
                if (control.Paused(job.Key))
                {
                    await control.WaitTurnAsync(job, DateTime.MinValue, ct);
                    continue;
                }
                try { await runner.RunScheduledAsync(job, ct); }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
                catch
                {
                    // ExecuteAsync đã ghi lỗi; vòng lặp không được dừng.
                }
                // Chu kỳ đếm từ lúc chạy xong (như trước); đổi chu kỳ trên màn hình áp dụng ngay cho lượt đang chờ.
                await control.WaitTurnAsync(job, DateTime.UtcNow, ct);
            }
        }
        catch (OperationCanceledException) { }
    }
}
