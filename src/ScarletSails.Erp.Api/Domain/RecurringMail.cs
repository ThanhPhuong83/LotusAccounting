using System.Globalization;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>
/// Email báo chứng từ định kỳ không tự lập được: chọn người nhận (người lưu mẫu; không nhận được thì quản trị đơn vị) và soạn thư gộp các mẫu lỗi.
/// Chỉ gửi khi lỗi mới / đổi nội dung (lượt chạy nền mỗi giờ không gửi lại cùng một lỗi).
/// </summary>
public static class RecurringMail
{
    public sealed record Person(int Id, string Name, string? Email, bool IsActive, bool CompanyOk);
    public sealed record Failure(int TemplateId, string Template, string VoucherType, string Error, int? OwnerId);

    /// <summary>Người lưu mẫu còn hoạt động, có email, vào được đơn vị → gửi người đó; không thì gửi các quản trị đơn vị (còn hoạt động, có email).</summary>
    public static List<Person> Recipients(Person? owner, IEnumerable<Person> admins)
    {
        static bool Reachable(Person p) => p.IsActive && p.CompanyOk && IsEmail(p.Email);
        if (owner is not null && Reachable(owner)) return [owner];
        return admins.Where(Reachable).DistinctBy(a => a.Email!.Trim().ToLowerInvariant()).ToList();
    }

    public static bool IsEmail(string? s)
        => !string.IsNullOrWhiteSpace(s) && System.Text.RegularExpressions.Regex.IsMatch(s.Trim(), @"^[^@\s]+@[^@\s]+\.[^@\s]+$");

    private static readonly Dictionary<string, string> Types = new()
    {
        ["PT"] = "Phiếu thu", ["PC"] = "Phiếu chi", ["BC"] = "Giấy báo có", ["BN"] = "Giấy báo nợ", ["PK"] = "Phiếu kế toán",
        ["HD"] = "Hoá đơn bán hàng", ["MH"] = "Hoá đơn mua hàng",
    };

    /// <param name="ownerFallback">Người nhận là quản trị (người lưu mẫu không nhận được thư) — thêm câu giải thích.</param>
    public static (string Subject, string Html) Build(string company, string recipient, IReadOnlyList<Failure> items, DateTime at, bool ownerFallback)
    {
        // Chỉ thoát ký tự đặc biệt HTML, giữ nguyên chữ có dấu (thư gửi UTF-8).
        static string E(string? s) => (s ?? "").Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;").Replace("'", "&#39;");
        var subject = items.Count == 1
            ? $"Chứng từ định kỳ không tự lập được: {items[0].Template}"
            : $"{items.Count} mẫu chứng từ định kỳ không tự lập được";
        var rows = string.Concat(items.Select(i =>
            $"<tr><td style=\"padding:4px 8px;border:1px solid #ddd\"><b>{E(i.Template)}</b><br><span style=\"color:#666\">{E(Types.GetValueOrDefault(i.VoucherType, i.VoucherType))}</span></td>" +
            $"<td style=\"padding:4px 8px;border:1px solid #ddd\">{E(i.Error)}</td></tr>"));
        var html =
            $"<p>Chào {E(recipient)},</p>" +
            $"<p>Lượt tự lập chứng từ định kỳ của <b>{E(company)}</b> lúc {at.ToString("HH:mm dd'/'MM'/'yyyy", CultureInfo.InvariantCulture)} " +
            $"không lập được {(items.Count == 1 ? "mẫu" : $"{items.Count} mẫu")} sau:</p>" +
            "<table style=\"border-collapse:collapse;font-size:14px\"><tr><th style=\"padding:4px 8px;border:1px solid #ddd;text-align:left\">Mẫu</th>" +
            "<th style=\"padding:4px 8px;border:1px solid #ddd;text-align:left\">Lý do</th></tr>" + rows + "</table>" +
            (ownerFallback ? "<p>Thư gửi quản trị vì người lưu mẫu không nhận được thư (tài khoản bị khoá, không có email hoặc không còn vào được đơn vị).</p>" : "") +
            "<p>Sửa nguyên nhân rồi vào <b>Tổng hợp › Chứng từ định kỳ</b>: lập kỳ đang chờ ở mục Đến hạn lập, hoặc mở mẫu và Lưu lại — chương trình sẽ thử lại " +
            "ở lượt sau. Các kỳ sau của mẫu tạm dừng cho tới khi kỳ lỗi được lập.</p>" +
            "<p style=\"color:#888;font-size:12px\">Thư tự động từ Scarlet Sails ERP. Tắt ở Hệ thống › Cấu hình thư điện tử.</p>";
        return (subject, html);
    }
}
