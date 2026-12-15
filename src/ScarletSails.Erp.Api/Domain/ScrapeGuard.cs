using System.Globalization;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Cấu hình chống quét dữ liệu (236) — bảng scrape_guard_settings (một dòng). Lớp có setter (Dapper không dựng record có mảng).</summary>
public sealed class ScrapeSettings
{
    public bool Enabled { get; set; } = true;
    public int UserPerMinute { get; set; } = 1200;
    public int IpPerMinute { get; set; } = 3000;
    public int WindowMinutes { get; set; } = 10;
    public int ReadLimit { get; set; } = 3000;
    public int DetailLimit { get; set; } = 600;
    public bool EndSession { get; set; }
    public bool Notify { get; set; } = true;
    public bool BlockBots { get; set; } = true;
    public string[] BotAgents { get; set; } = [];
    public List<IpRangeEntry> ExemptRanges { get; set; } = [];
    /// <summary>Cột exempt_ranges dạng JSON khi đọc từ CSDL (bộ bảo vệ chuyển sang ExemptRanges).</summary>
    public string? ExemptJson { get; set; }
    public int ExportRowsPerDay { get; set; }
    public bool ExportStamp { get; set; } = true;
    /// <summary>Số tệp xuất tối đa mỗi người mỗi ngày (0 = không giới hạn) — chặn kéo dữ liệu bằng nhiều tệp nhỏ / nhiều biểu mẫu.</summary>
    public int ExportFilesPerDay { get; set; }
    /// <summary>Đóng dấu người xuất cả lên biểu mẫu / báo cáo (BCTC, tờ khai, bảng kê). Mặc định tắt vì một số biểu mẫu nộp cơ quan nhà nước.</summary>
    public bool StampForms { get; set; }
    /// <summary>Mở bản ghi mồi thì kết thúc phiên ngay (239).</summary>
    public bool HoneyEndSession { get; set; }

    public const string SelectColumns = """
        enabled as "Enabled", user_per_minute as "UserPerMinute", ip_per_minute as "IpPerMinute", window_minutes as "WindowMinutes", read_limit as "ReadLimit",
        detail_limit as "DetailLimit", end_session as "EndSession", notify as "Notify", block_bots as "BlockBots", bot_agents as "BotAgents",
        exempt_ranges::text as "ExemptJson", export_rows_per_day as "ExportRowsPerDay", export_stamp as "ExportStamp",
        export_files_per_day as "ExportFilesPerDay", stamp_forms as "StampForms", honey_end_session as "HoneyEndSession"
        """;
}

public static class ScrapeRules
{
    public const int MaxBotAgents = 100;
    public const int MaxRanges = 50;

    /// <summary>Loại sự kiện → nhãn.</summary>
    public static readonly IReadOnlyDictionary<string, string> KindLabels = new Dictionary<string, string>
    {
        ["rate_user"] = "Tài khoản gọi quá nhanh",
        ["rate_ip"] = "Địa chỉ IP gọi quá nhanh",
        ["read_volume"] = "Đọc dữ liệu khối lượng lớn bất thường",
        ["detail_scan"] = "Mở lần lượt nhiều bản ghi (dò quét)",
        ["bot"] = "Bot / trình thu thập AI bị chặn",
        ["export_quota"] = "Vượt hạn mức xuất dữ liệu trong ngày",
        ["honeytoken"] = "Mở bản ghi mồi (dấu hiệu dò dữ liệu)",
    };

    /// <summary>Loại bản ghi mồi (239) → nhãn.</summary>
    public static readonly IReadOnlyDictionary<string, string> HoneyEntities = new Dictionary<string, string>
    {
        ["partner"] = "Đối tượng (khách hàng / nhà cung cấp)",
        ["item"] = "Mặt hàng",
        ["lead"] = "Khách tiềm năng",
    };

    /// <summary>Đường dẫn API mở chi tiết theo mã số: /api/{tiền tố}/{id}/… (239).</summary>
    private static readonly (string Prefix, string Entity)[] HoneyPaths =
    [
        ("/api/partners/", "partner"), ("/api/crm/customers/", "partner"), ("/api/pdp/subjects/partner/", "partner"),
        ("/api/items/", "item"), ("/api/atp/items/", "item"), ("/api/routings/", "item"), ("/api/cycle-count/abc/", "item"),
        ("/api/crm/leads/", "lead"),
    ];

    /// <summary>Tham số truy vấn lọc / tra cứu theo mã số (một hoặc nhiều, cách nhau dấu phẩy) (239).</summary>
    private static readonly Dictionary<string, string> HoneyParams = new(StringComparer.OrdinalIgnoreCase)
    {
        ["partner_id"] = "partner", ["partnerId"] = "partner", ["partner_ids"] = "partner", ["partnerIds"] = "partner",
        ["item_id"] = "item", ["itemId"] = "item", ["item"] = "item", ["item_ids"] = "item", ["itemIds"] = "item",
        ["lead_id"] = "lead", ["leadId"] = "lead",
    };

    /// <summary>
    /// Các bản ghi (loại, mã số) mà yêu cầu này mở hoặc tra cứu theo mã: đoạn số ngay sau tiền tố đường dẫn, hoặc giá trị tham số lọc theo mã.
    /// Danh sách thường (không lọc theo mã) không tính — bản ghi mồi nằm lẫn trong danh sách là bình thường.
    /// </summary>
    public static HashSet<(string Entity, int Id)> HoneyRefs(string path, IEnumerable<KeyValuePair<string, string?>> query)
    {
        var refs = new HashSet<(string, int)>();
        foreach (var (prefix, entity) in HoneyPaths)
        {
            if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
            var seg = path[prefix.Length..].Split('/', 2)[0];
            if (seg.Length is > 0 and <= 10 && seg.All(char.IsAsciiDigit) && int.TryParse(seg, out var id)) refs.Add((entity, id));
        }
        foreach (var (k, v) in query)
        {
            if (v is null || !HoneyParams.TryGetValue(k, out var entity)) continue;
            foreach (var part in v.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                if (part.Length <= 10 && part.All(char.IsAsciiDigit) && int.TryParse(part, out var id)) refs.Add((entity, id));
        }
        return refs;
    }

    /// <summary>Kiểm ngưỡng riêng của vai trò (null = theo mức chung; 0 = không giới hạn) — cùng mức tối thiểu như cấu hình chung.</summary>
    public static List<string> ValidateRoleLimit(int? userPerMinute, int? rowsPerDay, int? filesPerDay, ScrapeSettings general)
    {
        var errs = new List<string>();
        if (userPerMinute is < 0 or > 100_000) errs.Add("Số lượt gọi mỗi phút từ 0 (không giới hạn) đến 100.000.");
        else if (userPerMinute is > 0 and < 60) errs.Add("Số lượt gọi mỗi phút tối thiểu 60 — mở một màn hình có thể gọi vài chục lượt.");
        else if (userPerMinute is int u && general.IpPerMinute > 0 && (u == 0 || u > general.IpPerMinute))
            errs.Add($"Số lượt gọi mỗi phút của vai trò không vượt giới hạn theo IP ({general.IpPerMinute:N0}) — vượt thì giới hạn IP chặn trước, ngưỡng vai trò không có tác dụng.");
        if (rowsPerDay is < 0 or > 100_000_000) errs.Add("Số dòng xuất mỗi ngày từ 0 (không giới hạn) đến 100.000.000.");
        else if (rowsPerDay is > 0 and < 100) errs.Add("Số dòng xuất mỗi ngày tối thiểu 100.");
        if (filesPerDay is < 0 or > 100_000) errs.Add("Số tệp xuất mỗi ngày từ 0 (không giới hạn) đến 100.000.");
        else if (filesPerDay is > 0 and < 10) errs.Add("Số tệp xuất mỗi ngày tối thiểu 10.");
        return errs;
    }

    public static readonly IReadOnlyDictionary<string, string> ActionLabels = new Dictionary<string, string>
    {
        ["throttle"] = "Tạm chặn (429)",
        ["alert"] = "Cảnh báo",
        ["end_session"] = "Kết thúc phiên",
        ["block"] = "Chặn (403)",
        ["reject"] = "Từ chối xuất",
    };

    /// <summary>Loại sự kiện gửi email cho quản trị (bot bị chặn chỉ ghi nhật ký — rất nhiều và không phải người trong công ty).</summary>
    public static bool Notifies(string kind) => kind != "bot";

    /// <summary>Kiểm cấu hình; trả danh sách lỗi (tiếng Việt). Làm sạch danh sách bot (bỏ trống, bỏ trùng không phân biệt hoa thường).</summary>
    public static List<string> Validate(ScrapeSettings s, out string[] bots)
    {
        var errs = new List<string>();
        if (s.UserPerMinute is < 0 or > 100_000) errs.Add("Số lượt gọi mỗi phút của một tài khoản từ 0 (không giới hạn) đến 100.000.");
        else if (s.UserPerMinute is > 0 and < 60) errs.Add("Số lượt gọi mỗi phút của một tài khoản tối thiểu 60 — mở một màn hình có thể gọi vài chục lượt.");
        if (s.IpPerMinute is < 0 or > 100_000) errs.Add("Số lượt gọi mỗi phút từ một địa chỉ IP từ 0 (không giới hạn) đến 100.000.");
        else if (s.IpPerMinute is > 0 and < 120) errs.Add("Số lượt gọi mỗi phút từ một địa chỉ IP tối thiểu 120 — nhiều người trong văn phòng thường dùng chung một IP.");
        else if (s.IpPerMinute > 0 && s.UserPerMinute > 0 && s.IpPerMinute < s.UserPerMinute)
            errs.Add("Giới hạn theo IP không được nhỏ hơn giới hạn theo tài khoản (một IP có thể có nhiều người dùng).");
        if (s.WindowMinutes is < 1 or > 60) errs.Add("Cửa sổ phát hiện từ 1 đến 60 phút.");
        if (s.ReadLimit is < 0 or > 1_000_000) errs.Add("Ngưỡng lượt đọc từ 0 (tắt) đến 1.000.000.");
        else if (s.ReadLimit is > 0 and < 100) errs.Add("Ngưỡng lượt đọc tối thiểu 100 trong cửa sổ.");
        if (s.DetailLimit is < 0 or > 1_000_000) errs.Add("Ngưỡng mở từng bản ghi từ 0 (tắt) đến 1.000.000.");
        else if (s.DetailLimit is > 0 and < 50) errs.Add("Ngưỡng mở từng bản ghi tối thiểu 50 trong cửa sổ.");
        if (s.ExportRowsPerDay is < 0 or > 100_000_000) errs.Add("Hạn mức xuất mỗi ngày từ 0 (không giới hạn) đến 100.000.000 dòng.");
        else if (s.ExportRowsPerDay is > 0 and < 100) errs.Add("Hạn mức xuất mỗi ngày tối thiểu 100 dòng.");
        if (s.ExportFilesPerDay is < 0 or > 100_000) errs.Add("Số tệp xuất mỗi ngày từ 0 (không giới hạn) đến 100.000.");
        else if (s.ExportFilesPerDay is > 0 and < 10) errs.Add("Số tệp xuất mỗi ngày tối thiểu 10 — kế toán thường xuất nhiều báo cáo trong ngày.");

        var list = new List<string>();
        foreach (var raw in s.BotAgents ?? [])
        {
            var b = (raw ?? "").Trim();
            if (b.Length == 0) continue;
            if (b.Length < 3 || b.Length > 60) { errs.Add($"Mẫu nhận diện bot \"{b}\" phải dài 3–60 ký tự."); continue; }
            if (b.Any(char.IsControl)) { errs.Add($"Mẫu nhận diện bot \"{b}\" có ký tự không hợp lệ."); continue; }
            if (!list.Any(x => string.Equals(x, b, StringComparison.OrdinalIgnoreCase))) list.Add(b);
        }
        if (list.Count > MaxBotAgents) errs.Add($"Tối đa {MaxBotAgents} mẫu nhận diện bot.");
        if (s.BlockBots && list.Count == 0) errs.Add("Bật chặn bot thì cần ít nhất một mẫu nhận diện (User-Agent).");
        bots = list.ToArray();
        return errs;
    }

    /// <summary>Mẫu bot khớp User-Agent (chứa, không phân biệt hoa thường); null nếu không khớp.</summary>
    public static string? BotMatch(string? userAgent, IEnumerable<string> patterns)
    {
        if (string.IsNullOrWhiteSpace(userAgent)) return null;
        foreach (var p in patterns)
            if (p.Length > 0 && userAgent.Contains(p, StringComparison.OrdinalIgnoreCase)) return p;
        return null;
    }

    /// <summary>Đường dẫn API không tính vào giới hạn / phát hiện: kiểm tra kết nối của thanh trạng thái.</summary>
    public static bool Ignored(string path)
        => path.Equals("/api/ping", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Lượt mở một bản ghi theo mã số: đường dẫn có một đoạn toàn chữ số (vd /api/vouchers/123, /api/partners/45/contacts).
    /// Dò quét kiểu tăng dần mã số để kéo từng chứng từ / khách hàng sẽ làm số này tăng nhanh.
    /// </summary>
    public static bool IsDetailPath(string path)
    {
        foreach (var seg in path.Split('/', StringSplitOptions.RemoveEmptyEntries))
            if (seg.Length is > 0 and <= 12 && seg.All(char.IsAsciiDigit)) return true;
        return false;
    }

    /// <summary>Dấu người xuất ở chân trang tệp Excel / PDF.</summary>
    public static string Stamp(string username, string? fullName, DateTime vnNow)
        => $"Xuất bởi {username}{(string.IsNullOrWhiteSpace(fullName) || fullName == username ? "" : $" ({fullName.Trim()})")} lúc {vnNow.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture)}";

    /// <summary>Thông báo khi vượt hạn mức số tệp xuất trong ngày.</summary>
    public static string ExportFilesMessage(int files, int limit)
        => $"Hôm nay bạn đã xuất {files:N0} tệp — đã hết hạn mức {limit:N0} tệp / ngày. Liên hệ quản trị nếu cần xuất thêm.";

    /// <summary>Thông báo khi vượt hạn mức xuất trong ngày.</summary>
    public static string ExportQuotaMessage(long used, long rows, int limit)
        => used >= limit
            ? $"Hôm nay bạn đã xuất {used:N0} dòng — đã hết hạn mức {limit:N0} dòng / ngày. Liên hệ quản trị nếu cần xuất thêm."
            : $"Tệp này có {rows:N0} dòng, hôm nay bạn đã xuất {used:N0} / {limit:N0} dòng cho phép — vượt hạn mức. Lọc bớt dữ liệu hoặc liên hệ quản trị.";
}

/// <summary>
/// Bộ đếm theo cửa sổ trượt gồm các ô thời gian cố định (vd 12 ô × 5 giây = 60 giây, hoặc 10 ô × 60 giây = 10 phút).
/// Mỗi lượt cộng vào ô của thời điểm hiện tại; tổng = các ô còn trong cửa sổ. An toàn đa luồng (khoá riêng mỗi bộ đếm).
/// </summary>
public sealed class SlidingCounter(int buckets, int bucketSeconds)
{
    private readonly long[] _slot = new long[buckets];
    private readonly int[] _count = new int[buckets];
    public DateTime LastHit { get; private set; }

    public int Buckets => buckets;

    /// <summary>Cộng một lượt, trả tổng trong cửa sổ (kể cả lượt này).</summary>
    public int Hit(DateTime utcNow)
    {
        lock (_slot)
        {
            var s = utcNow.Ticks / TimeSpan.TicksPerSecond / bucketSeconds;
            var i = (int)(s % buckets);
            if (_slot[i] != s) { _slot[i] = s; _count[i] = 0; }
            _count[i]++;
            LastHit = utcNow;
            return SumLocked(s);
        }
    }

    public int Total(DateTime utcNow)
    {
        lock (_slot) return SumLocked(utcNow.Ticks / TimeSpan.TicksPerSecond / bucketSeconds);
    }

    private int SumLocked(long s)
    {
        var sum = 0;
        for (var k = 0; k < buckets; k++)
            if (_slot[k] > s - buckets && _slot[k] <= s) sum += _count[k];
        return sum;
    }
}
