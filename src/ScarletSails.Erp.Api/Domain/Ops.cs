namespace ScarletSails.Erp.Api.Domain;

/// <summary>Kết quả một lần chạy tác vụ nền: số việc đã làm, số việc lỗi (vd đơn vị đồng bộ HĐĐT lỗi), câu tóm tắt.</summary>
public sealed record JobResult(int Items, string? Message = null, int Errors = 0, string? ErrorText = null);

public sealed class OpsSettings
{
    public int BackupMaxAgeHours { get; set; } = 26;
    public int DrillMaxAgeDays { get; set; } = 90;
    public bool OffsiteRequired { get; set; } = true;
    public int ErrorSpike24h { get; set; } = 20;
    public int DiskMinFreePct { get; set; } = 10;
    public int JobErrorStreak { get; set; } = 3;
    public int JobRunsKeepDays { get; set; } = 90;
    public bool NotifyEnabled { get; set; } = true;
    public string NotifyEmails { get; set; } = "";
    public int? NotifyCompanyId { get; set; }
    public int RenotifyHours { get; set; } = 24;
    public DateTime? UpdatedAt { get; set; }

    public const string SelectColumns = """
        backup_max_age_hours as "BackupMaxAgeHours", drill_max_age_days as "DrillMaxAgeDays", offsite_required as "OffsiteRequired",
        error_spike_24h as "ErrorSpike24h", disk_min_free_pct as "DiskMinFreePct", job_error_streak as "JobErrorStreak", job_runs_keep_days as "JobRunsKeepDays",
        notify_enabled as "NotifyEnabled", notify_emails as "NotifyEmails", notify_company_id as "NotifyCompanyId", renotify_hours as "RenotifyHours",
        updated_at as "UpdatedAt"
        """;
}

// Chính sách snake_case không tách chữ số ("ErrorSpike24h" → "error_spike24h") — đặt tên trường JSON rõ.
public sealed record OpsSettingsInput(int BackupMaxAgeHours, int DrillMaxAgeDays, bool OffsiteRequired,
    [property: System.Text.Json.Serialization.JsonPropertyName("error_spike_24h")] int ErrorSpike24h, int DiskMinFreePct, int JobErrorStreak,
    int JobRunsKeepDays, bool NotifyEnabled, string? NotifyEmails, int? NotifyCompanyId, int RenotifyHours);

public sealed class BackupRunRow
{
    public long Id { get; set; }
    public string Kind { get; set; } = "";
    public DateTime StartedAt { get; set; }
    public DateTime FinishedAt { get; set; }
    public string Status { get; set; } = "";
    public string? Host { get; set; }
    public string? DbName { get; set; }
    public string? FilePath { get; set; }
    public long? SizeBytes { get; set; }
    public int? TablesCount { get; set; }
    public long? RowsTotal { get; set; }
    public int? FilesCount { get; set; }
    public long? FilesBytes { get; set; }
    public int? FilesBad { get; set; }
    public int? TablesMismatch { get; set; }
    public long? DurationMs { get; set; }
    public long? BackupRunId { get; set; }
    public decimal? BackupAgeHours { get; set; }
    public string? OffsiteStatus { get; set; }
    public string? OffsiteNote { get; set; }
    public decimal? DiskFreePct { get; set; }
    public string? Message { get; set; }
}

public sealed class JobStatusRow
{
    public string Job { get; set; } = "";
    public DateTime? LastStartedAt { get; set; }
    public DateTime? LastFinishedAt { get; set; }
    public string? LastStatus { get; set; }
    public int? LastItems { get; set; }
    public string? LastMessage { get; set; }
    public string? LastError { get; set; }
    public DateTime? LastOkAt { get; set; }
    public DateTime? LastErrorAt { get; set; }
    public int ConsecutiveErrors { get; set; }
    public long RunsTotal { get; set; }
    public bool Running { get; set; }
}

/// <summary>Tác vụ nền như đăng ký trong JobRegistry (bật theo cấu hình máy chủ) kèm trạng thái lần chạy cuối. Interval = chu kỳ đang áp dụng
/// (chu kỳ riêng đặt trên màn hình nếu có — 213), DefaultInterval = chu kỳ cấu hình máy chủ; Paused = tạm dừng chạy theo lịch trên màn hình.</summary>
public sealed record JobView(string Key, string Label, string Description, TimeSpan Interval, bool Enabled, string? DisabledReason, JobStatusRow? Status,
    bool Paused = false, string? PausedNote = null, TimeSpan? DefaultInterval = null);

/// <summary>Điều khiển tác vụ nền trên màn hình (213).</summary>
public static class JobControlRules
{
    public const int MinSeconds = 5, MaxSeconds = 604800;

    public static List<string> Validate(bool paused, int? intervalSeconds, string? note)
    {
        var errs = new List<string>();
        if (intervalSeconds is < MinSeconds or > MaxSeconds) errs.Add("Chu kỳ từ 5 giây đến 7 ngày (604800 giây).");
        if (paused && string.IsNullOrWhiteSpace(note)) errs.Add("Tạm dừng tác vụ phải ghi lý do.");
        if (note?.Trim().Length > 300) errs.Add("Lý do / ghi chú tối đa 300 ký tự.");
        return errs;
    }

    /// <summary>Chu kỳ đang áp dụng: chu kỳ riêng nếu có, không thì chu kỳ cấu hình máy chủ.</summary>
    public static TimeSpan Effective(TimeSpan configured, int? intervalSeconds) => intervalSeconds is int s ? TimeSpan.FromSeconds(s) : configured;

    /// <summary>Không tạm dừng, không chu kỳ riêng, không ghi chú → bỏ dòng điều khiển (trở về theo cấu hình máy chủ).</summary>
    public static bool IsDefault(bool paused, int? intervalSeconds, string? note) => !paused && intervalSeconds is null && string.IsNullOrWhiteSpace(note);

    /// <summary>Còn phải chờ bao lâu tới lượt chạy kế (đã tính chu kỳ mới); tạm dừng → null (chờ tới khi bỏ tạm dừng).</summary>
    public static TimeSpan? Remaining(DateTime lastRunUtc, TimeSpan interval, bool paused, DateTime nowUtc)
        => paused ? null : lastRunUtc + interval - nowUtc is var d && d > TimeSpan.Zero ? d : TimeSpan.Zero;
}

public sealed record DiskInfo(string Label, string Path, long TotalBytes, long FreeBytes)
{
    public decimal FreePct => TotalBytes <= 0 ? 100 : Math.Round(FreeBytes * 100m / TotalBytes, 1);
}

public sealed record OpsSnapshot(
    BackupRunRow? LastBackup, BackupRunRow? LastOkBackup, BackupRunRow? LastDrill, IReadOnlyList<JobView> Jobs, long Errors24h,
    IReadOnlyList<DiskInfo> Disks, DateTime AppStartedAt);

/// <summary>Một mục kiểm tra: ok / warn (cần xem) / crit (nghiêm trọng). Key ổn định để theo dõi cảnh báo đã gửi.</summary>
public sealed record OpsCheck(string Key, string Area, string Level, string Title, string Message);

public sealed record AlertState(string Key, string Level, DateTime? NotifiedAt, string? NotifiedLevel, DateTime? ResolvedAt, bool ResolvedNotified);

public sealed record NotifyPlan(IReadOnlyList<OpsCheck> Alerts, IReadOnlyList<string> Resolved)
{
    public bool Any => Alerts.Count > 0 || Resolved.Count > 0;
}

public static class OpsRules
{
    public const string Ok = "ok", Warn = "warn", Crit = "crit";
    public const string MonitorJob = "ops-monitor";

    public static readonly IReadOnlyDictionary<string, string> LevelLabels = new Dictionary<string, string>
    {
        [Ok] = "Ổn", [Warn] = "Cần xem", [Crit] = "Nghiêm trọng",
    };

    public static string? Validate(OpsSettingsInput i)
    {
        if (i.BackupMaxAgeHours is < 1 or > 720) return "Tuổi tối đa bản sao lưu từ 1 đến 720 giờ.";
        if (i.DrillMaxAgeDays is < 1 or > 3650) return "Khôi phục thử lại sau tối đa từ 1 đến 3650 ngày.";
        if (i.ErrorSpike24h is < 1 or > 1_000_000) return "Ngưỡng lỗi trong 24 giờ phải từ 1.";
        if (i.DiskMinFreePct is < 1 or > 90) return "Ngưỡng dung lượng đĩa còn trống từ 1% đến 90%.";
        if (i.JobErrorStreak is < 1 or > 100) return "Số lần lỗi liên tiếp của tác vụ nền từ 1 đến 100.";
        if (i.JobRunsKeepDays is < 1 or > 3650) return "Giữ lịch sử tác vụ nền từ 1 đến 3650 ngày.";
        if (i.RenotifyHours is < 1 or > 720) return "Nhắc lại cảnh báo sau từ 1 đến 720 giờ.";
        ErrorRules.ParseEmails(i.NotifyEmails, out var err);
        return err;
    }

    /// <summary>Tác vụ quá hạn không chạy: quá 2 chu kỳ + 10 phút kể từ lần bắt đầu cuối (chưa chạy lần nào: kể từ lúc máy chủ khởi động).</summary>
    public static bool Overdue(JobView j, DateTime now, DateTime appStartedAt)
    {
        if (!j.Enabled || j.Paused || j.Status?.Running == true) return false;
        var since = j.Status?.LastStartedAt is { } s && s > appStartedAt ? s : appStartedAt;
        return now - since > j.Interval * 2 + TimeSpan.FromMinutes(10);
    }

    /// <summary>Đang chạy quá lâu: quá max(2 chu kỳ, 1 giờ).</summary>
    public static bool Stuck(JobView j, DateTime now)
        => j.Enabled && j.Status is { Running: true, LastStartedAt: { } s } && now - s > Max(j.Interval * 2, TimeSpan.FromHours(1));

    private static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;

    public static string Ago(DateTime at, DateTime now)
    {
        var d = now - at;
        if (d.TotalMinutes < 1) return "vừa xong";
        if (d.TotalHours < 1) return $"{(int)d.TotalMinutes} phút trước";
        if (d.TotalDays < 2) return $"{(int)d.TotalHours} giờ trước";
        return $"{(int)d.TotalDays} ngày trước";
    }

    public static string Interval(TimeSpan t)
        => t.TotalMinutes < 1 ? $"{(int)t.TotalSeconds} giây"
            : t.TotalHours < 1 ? $"{(int)t.TotalMinutes} phút"
            : t.TotalDays < 1 ? (t.TotalHours % 1 == 0 ? $"{(int)t.TotalHours} giờ" : $"{(int)t.TotalMinutes} phút")
            : $"{(int)t.TotalDays} ngày";

    /// <summary>Đánh giá toàn bộ mục kiểm tra (mỗi mục một dòng, kể cả mục ổn — màn hình hiện đủ).</summary>
    public static List<OpsCheck> Evaluate(OpsSnapshot s, OpsSettings cfg, DateTime now)
    {
        var list = new List<OpsCheck>();

        // Sao lưu.
        if (s.LastOkBackup is null)
            list.Add(new("backup", "backup", Crit, "Sao lưu CSDL", s.LastBackup is null
                ? "Chưa ghi nhận bản sao lưu nào — cài lịch sao lưu hằng đêm (deploy/backup-db.sh) trên máy chủ."
                : $"Chưa có bản sao lưu thành công; lần gần nhất lỗi: {s.LastBackup.Message}"));
        else if (s.LastBackup is { Status: "error" } lb && lb.FinishedAt > s.LastOkBackup.FinishedAt)
            list.Add(new("backup", "backup", Crit, "Sao lưu CSDL",
                $"Lần sao lưu gần nhất ({Ago(lb.FinishedAt, now)}) lỗi: {lb.Message}. Bản thành công cuối: {Ago(s.LastOkBackup.FinishedAt, now)}."));
        else if (now - s.LastOkBackup.FinishedAt > TimeSpan.FromHours(cfg.BackupMaxAgeHours))
            list.Add(new("backup", "backup", Crit, "Sao lưu CSDL",
                $"Quá {cfg.BackupMaxAgeHours} giờ không có bản sao lưu mới (bản cuối: {Ago(s.LastOkBackup.FinishedAt, now)}) — kiểm tra lịch sao lưu trên máy chủ."));
        else
            list.Add(new("backup", "backup", Ok, "Sao lưu CSDL", $"Bản sao lưu cuối {Ago(s.LastOkBackup.FinishedAt, now)}."));

        // Chép ra ngoài máy chủ.
        if (cfg.OffsiteRequired && s.LastOkBackup is { } ok)
        {
            list.Add(ok.OffsiteStatus switch
            {
                "ok" => new("offsite", "backup", Ok, "Chép bản sao lưu ra ngoài máy chủ", "Bản sao lưu cuối đã được chép ra ngoài."),
                "error" => new("offsite", "backup", Crit, "Chép bản sao lưu ra ngoài máy chủ", $"Chép ra ngoài lỗi: {ok.OffsiteNote}"),
                _ => new("offsite", "backup", Warn, "Chép bản sao lưu ra ngoài máy chủ",
                    "Bản sao lưu chỉ nằm trên máy chủ — hỏng ổ / mất máy chủ là mất cả bản sao lưu. Đặt OFFSITE_CMD cho backup-db.sh."),
            });
        }

        // Ổ chứa bản sao lưu.
        if (s.LastBackup?.DiskFreePct is { } bpct && bpct < cfg.DiskMinFreePct)
            list.Add(new("disk:backup", "disk", Crit, "Ổ chứa bản sao lưu", $"Ổ chứa thư mục sao lưu chỉ còn {bpct:0.#}% trống (ngưỡng {cfg.DiskMinFreePct}%)."));

        // Khôi phục thử.
        if (s.LastDrill is null)
            list.Add(new("drill", "drill", Warn, "Khôi phục thử", "Chưa khôi phục thử lần nào — chưa chắc bản sao lưu dùng được. Chạy deploy/restore-drill.sh ngoài giờ."));
        else if (s.LastDrill.Status == "error")
            list.Add(new("drill", "drill", Crit, "Khôi phục thử", $"Lần khôi phục thử gần nhất ({Ago(s.LastDrill.FinishedAt, now)}) lỗi: {s.LastDrill.Message}"));
        else if (now - s.LastDrill.FinishedAt > TimeSpan.FromDays(cfg.DrillMaxAgeDays))
            list.Add(new("drill", "drill", Warn, "Khôi phục thử", $"Quá {cfg.DrillMaxAgeDays} ngày chưa khôi phục thử lại (lần cuối: {Ago(s.LastDrill.FinishedAt, now)})."));
        else
            list.Add(new("drill", "drill", Ok, "Khôi phục thử", $"Khôi phục thử thành công {Ago(s.LastDrill.FinishedAt, now)}."));

        // Tác vụ nền.
        foreach (var j in s.Jobs)
        {
            var key = "job:" + j.Key;
            // Tác vụ tắt không cảnh báo. Chính tác vụ theo dõi không tự đánh giá: lúc đánh giá nó đang chạy (kết quả cũ), lỗi gửi thư hiện riêng
            // (last_notify_error); nó ngừng chạy thì cũng không ai gửi được cảnh báo — màn hình hiện "lần kiểm tra tự động cuối".
            if (!j.Enabled || j.Key == MonitorJob)
                continue;
            if (j.Paused && j.Status?.Running != true)
                list.Add(new(key, "job", Ok, j.Label, $"Tạm dừng chạy theo lịch trên màn hình: {ErrorRules.Cut(j.PausedNote, 200)}"));
            else if (Stuck(j, now))
                list.Add(new(key, "job", Warn, j.Label, $"Đang chạy quá lâu (bắt đầu {Ago(j.Status!.LastStartedAt!.Value, now)})."));
            else if (j.Status is { LastStatus: "error" } st)
                list.Add(new(key, "job", st.ConsecutiveErrors >= cfg.JobErrorStreak ? Crit : Warn, j.Label,
                    $"Lần chạy cuối lỗi ({st.ConsecutiveErrors} lần liên tiếp): {ErrorRules.Cut(st.LastError, 300)}"));
            else if (Overdue(j, now, s.AppStartedAt))
                list.Add(new(key, "job", Warn, j.Label,
                    j.Status?.LastStartedAt is { } ls ? $"Quá hạn không chạy (chu kỳ {Interval(j.Interval)}, lần cuối {Ago(ls, now)})." : $"Chưa chạy lần nào (chu kỳ {Interval(j.Interval)})."));
            else
                list.Add(new(key, "job", Ok, j.Label, j.Status?.LastFinishedAt is { } lf ? $"Chạy ổn, lần cuối {Ago(lf, now)}." : "Chờ lần chạy đầu."));
        }

        // Lỗi hệ thống.
        list.Add(s.Errors24h >= cfg.ErrorSpike24h
            ? new("errors", "errors", Warn, "Lỗi hệ thống", $"{s.Errors24h:N0} lần lỗi trong 24 giờ qua (ngưỡng {cfg.ErrorSpike24h}) — xem Nhật ký lỗi hệ thống.")
            : new("errors", "errors", Ok, "Lỗi hệ thống", $"{s.Errors24h:N0} lần lỗi trong 24 giờ qua."));

        // Ổ đĩa của máy chủ API.
        foreach (var d in s.Disks)
            list.Add(d.FreePct < cfg.DiskMinFreePct
                ? new("disk:" + d.Label, "disk", Crit, "Ổ đĩa: " + d.Label, $"Chỉ còn {d.FreePct:0.#}% trống ({Size(d.FreeBytes)} / {Size(d.TotalBytes)}) — ngưỡng {cfg.DiskMinFreePct}%.")
                : new("disk:" + d.Label, "disk", Ok, "Ổ đĩa: " + d.Label, $"Còn {d.FreePct:0.#}% trống ({Size(d.FreeBytes)} / {Size(d.TotalBytes)})."));
        return list;
    }

    public static string Subject(IReadOnlyList<OpsCheck> alerts, int resolved)
    {
        if (alerts.Count == 0) return $"[ERP] Vận hành: {resolved} cảnh báo đã ổn trở lại";
        var crit = alerts.Count(a => a.Level == Crit);
        var warn = alerts.Count - crit;
        var parts = new List<string>();
        if (crit > 0) parts.Add($"{crit} nghiêm trọng");
        if (warn > 0) parts.Add($"{warn} cần xem");
        return $"[ERP] Cảnh báo vận hành: {string.Join(", ", parts)}";
    }

    public static string Size(long bytes)
    {
        string[] u = ["B", "KB", "MB", "GB", "TB"];
        double v = bytes;
        var i = 0;
        while (v >= 1024 && i < u.Length - 1) { v /= 1024; i++; }
        return i == 0 ? $"{bytes} B" : $"{v:0.#} {u[i]}";
    }

    /// <summary>
    /// Cảnh báo cần gửi: mới xuất hiện, nâng mức (warn → crit), hoặc đã gửi quá renotifyHours; cảnh báo đã hết (đã từng gửi) → báo "đã ổn" một lần.
    /// </summary>
    public static NotifyPlan PlanNotify(IReadOnlyList<OpsCheck> checks, IReadOnlyList<AlertState> stored, DateTime now, int renotifyHours)
    {
        var active = checks.Where(c => c.Level != Ok).ToList();
        var byKey = stored.ToDictionary(s => s.Key);
        var send = new List<OpsCheck>();
        foreach (var c in active)
        {
            if (!byKey.TryGetValue(c.Key, out var s) || s.ResolvedAt is not null || s.NotifiedAt is null) { send.Add(c); continue; }
            if (c.Level == Crit && s.NotifiedLevel != Crit) { send.Add(c); continue; }
            if (now - s.NotifiedAt.Value >= TimeSpan.FromHours(renotifyHours)) send.Add(c);
        }
        var activeKeys = active.Select(c => c.Key).ToHashSet();
        var resolved = stored.Where(s => !activeKeys.Contains(s.Key) && s.NotifiedAt is not null && !s.ResolvedNotified).Select(s => s.Key).ToList();
        return new NotifyPlan(send, resolved);
    }
}
