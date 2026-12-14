using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ScarletSails.Erp.Api.Domain;

public sealed record WebhookEvent(string Code, string Label, string Group);

/// <summary>Webhook (208): danh mục sự kiện (từ nhật ký thay đổi), suy sự kiện từ một dòng change_log, chữ ký HMAC, nấc thử lại, kiểm địa chỉ.</summary>
public static class WebhookRules
{
    public const string Ping = "ping";
    public const int MaxAttempts = 6;

    /// <summary>Bảng nguồn → tiền tố sự kiện.</summary>
    public static readonly IReadOnlyDictionary<string, string> Tables = new Dictionary<string, string>
    {
        ["vouchers"] = "voucher", ["orders"] = "order", ["partners"] = "partner", ["items"] = "item",
    };

    public static readonly IReadOnlyList<WebhookEvent> Events =
    [
        new("voucher.created", "Thêm chứng từ", "Chứng từ"), new("voucher.updated", "Sửa chứng từ", "Chứng từ"), new("voucher.posted", "Ghi sổ chứng từ", "Chứng từ"),
        new("voucher.unposted", "Bỏ ghi sổ chứng từ", "Chứng từ"), new("voucher.deleted", "Xoá chứng từ", "Chứng từ"),
        new("order.created", "Thêm đơn hàng", "Đơn hàng"), new("order.updated", "Sửa đơn hàng", "Đơn hàng"), new("order.deleted", "Xoá đơn hàng", "Đơn hàng"),
        new("partner.created", "Thêm đối tượng", "Danh mục"), new("partner.updated", "Sửa đối tượng", "Danh mục"), new("partner.deleted", "Xoá đối tượng", "Danh mục"),
        new("item.created", "Thêm vật tư hàng hoá", "Danh mục"), new("item.updated", "Sửa vật tư hàng hoá", "Danh mục"), new("item.deleted", "Xoá vật tư hàng hoá", "Danh mục"),
    ];

    public static bool Known(string code) => Events.Any(e => e.Code == code);

    /// <summary>
    /// Sự kiện của một dòng change_log: I → created, D → deleted, U → posted / unposted khi trạng thái chứng từ đổi sang / từ "posted", còn lại updated.
    /// changes: {cột: [cũ, mới]}.
    /// </summary>
    public static string? EventOf(string table, char op, JsonElement changes)
    {
        if (!Tables.TryGetValue(table, out var prefix)) return null;
        if (op == 'I') return prefix + ".created";
        if (op == 'D') return prefix + ".deleted";
        if (op != 'U') return null;
        if (prefix == "voucher" && changes.ValueKind == JsonValueKind.Object && changes.TryGetProperty("status", out var st)
            && st.ValueKind == JsonValueKind.Array && st.GetArrayLength() == 2)
        {
            string? o = st[0].ValueKind == JsonValueKind.String ? st[0].GetString() : null, n = st[1].ValueKind == JsonValueKind.String ? st[1].GetString() : null;
            if (n == "posted" && o != "posted") return "voucher.posted";
            if (o == "posted" && n != "posted") return "voucher.unposted";
        }
        return prefix + ".updated";
    }

    /// <summary>Chữ ký: hex(HMAC-SHA256(khoá, "{timestamp}.{thân}")) — bên nhận kiểm cả thời điểm để chống gửi lại.</summary>
    public static string Sign(string secret, long timestamp, string body)
        => Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes($"{timestamp}.{body}"))).ToLowerInvariant();

    /// <summary>Thử lại sau lần gửi lỗi thứ n (1-based): 1 phút, 5 phút, 30 phút, 2 giờ, 6 giờ; hết → null (lỗi hẳn).</summary>
    public static TimeSpan? RetryAfter(int attempts) => attempts switch
    {
        1 => TimeSpan.FromMinutes(1), 2 => TimeSpan.FromMinutes(5), 3 => TimeSpan.FromMinutes(30), 4 => TimeSpan.FromHours(2), 5 => TimeSpan.FromHours(6), _ => null,
    };

    public static List<string> Validate(string? name, string? url, IReadOnlyCollection<string> events, string? secretEnv)
    {
        var e = new List<string>();
        if (string.IsNullOrWhiteSpace(name)) e.Add("Nhập tên webhook.");
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https") || !string.IsNullOrEmpty(u.UserInfo))
            e.Add("Địa chỉ nhận phải là http / https đầy đủ (không kèm tên đăng nhập trong địa chỉ).");
        if (events.Count == 0) e.Add("Chọn ít nhất một sự kiện.");
        else if (events.FirstOrDefault(x => !Known(x)) is { } bad) e.Add($"Sự kiện không có: {bad}.");
        if (!string.IsNullOrWhiteSpace(secretEnv) && !System.Text.RegularExpressions.Regex.IsMatch(secretEnv.Trim(), "^[A-Za-z_][A-Za-z0-9_]{0,99}$"))
            e.Add("Tên biến môi trường chứa khoá ký chỉ gồm chữ, số, dấu gạch dưới.");
        return e;
    }
}
