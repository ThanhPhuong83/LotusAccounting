namespace ScarletSails.Erp.Api.Domain;

/// <summary>Góp ý / báo lỗi (210): loại, trạng thái, mức ưu tiên; ai được đổi trạng thái gì.</summary>
public static class IssueRules
{
    public static readonly IReadOnlyDictionary<string, string> Kinds = new Dictionary<string, string> { ["bug"] = "Báo lỗi", ["question"] = "Hỏi cách dùng", ["request"] = "Đề xuất" };
    public static readonly IReadOnlyDictionary<string, string> Statuses = new Dictionary<string, string>
    {
        ["open"] = "Mới", ["in_progress"] = "Đang xử lý", ["resolved"] = "Đã xử lý", ["closed"] = "Đã đóng",
    };
    public static readonly IReadOnlyDictionary<string, string> Priorities = new Dictionary<string, string> { ["low"] = "Thấp", ["normal"] = "Bình thường", ["high"] = "Cao" };

    public static List<string> ValidateNew(string? kind, string? title, string? body)
    {
        var e = new List<string>();
        if (kind is null || !Kinds.ContainsKey(kind)) e.Add("Chọn loại: báo lỗi / hỏi cách dùng / đề xuất.");
        if (string.IsNullOrWhiteSpace(title) || title.Trim().Length > 200) e.Add("Tiêu đề 1–200 ký tự.");
        if (string.IsNullOrWhiteSpace(body) || body.Trim().Length > 10000) e.Add("Nội dung 1–10.000 ký tự.");
        return e;
    }

    /// <summary>
    /// Đổi trạng thái: quản trị đổi tự do; người gửi chỉ đóng phiếu của mình (mọi trạng thái) hoặc mở lại phiếu đã xử lý / đã đóng. null = được phép, khác = lý do từ chối.
    /// </summary>
    public static string? CanSetStatus(string from, string to, bool admin, bool owner)
    {
        if (!Statuses.ContainsKey(to)) return "Trạng thái không có.";
        if (from == to) return null;
        if (admin) return null;
        if (!owner) return "Chỉ người gửi hoặc quản trị đổi được trạng thái.";
        if (to == "closed") return null;
        if (to == "open" && from is "resolved" or "closed") return null;
        return "Người gửi chỉ đóng phiếu hoặc mở lại phiếu đã xử lý / đã đóng.";
    }
}
