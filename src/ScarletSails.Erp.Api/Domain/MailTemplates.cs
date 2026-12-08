using System.Text;
using System.Text.RegularExpressions;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>
/// Mẫu thư do đơn vị tự soạn: văn bản thường + trường {{ten_truong}}. Đoạn cách nhau bằng dòng trống; xuống dòng trong đoạn giữ nguyên.
/// Trường "khối" (bảng, tài khoản nhận tiền, chữ ký) là HTML do phần mềm dựng; trường thường được thoát ký tự HTML.
/// Nhiều mức theo số ngày quá hạn: dùng mẫu có "từ N ngày" lớn nhất không vượt số ngày quá hạn lâu nhất của khách.
/// </summary>
public static partial class MailTemplates
{
    public sealed record Field(string Key, string Label, bool Html = false);

    public sealed record Template(int MinDays, string Subject, string Body);

    public const int MaxLevels = 5;

    public static readonly Field[] DebtFields =
    [
        new("ten_khach", "Tên khách hàng"), new("ma_khach", "Mã khách hàng"), new("ngay", "Ngày nhắc"),
        new("tong_qua_han", "Tổng nợ quá hạn"), new("so_khoan", "Số khoản quá hạn"), new("qua_han_lau_nhat", "Số ngày quá hạn lâu nhất"),
        new("tong_cong_no", "Tổng công nợ (gồm chưa đến hạn)"),
        new("ten_don_vi", "Tên đơn vị"), new("ma_so_thue", "Mã số thuế đơn vị"), new("dia_chi", "Địa chỉ đơn vị"), new("dien_thoai", "Điện thoại đơn vị"),
        new("email_don_vi", "Email đơn vị"),
        new("bang_hoa_don", "Bảng các khoản quá hạn", true), new("tai_khoan_nhan", "Tài khoản ngân hàng nhận tiền", true),
        new("chu_ky", "Khối ký tên đơn vị", true),
    ];

    public const string DefaultDebtSubject = "{{ten_don_vi}}: thông báo công nợ quá hạn đến ngày {{ngay}}";

    public const string DefaultDebtBody = """
        Kính gửi {{ten_khach}},

        {{ten_don_vi}} xin thông báo các khoản đã quá hạn thanh toán đến ngày {{ngay}}:

        {{bang_hoa_don}}

        Kèm theo thư là biên bản đối chiếu công nợ (PDF) để Quý khách kiểm tra.

        Kính đề nghị Quý khách thu xếp thanh toán. Nếu Quý khách đã thanh toán, xin bỏ qua thư này và báo lại để chúng tôi đối chiếu.

        {{chu_ky}}
        """;

    public static readonly Template DefaultDebt = new(0, DefaultDebtSubject, DefaultDebtBody);

    /// <summary>Thoát ký tự HTML tối thiểu (giữ nguyên chữ có dấu để thư gọn, dễ đọc).</summary>
    public static string Esc(string? s) => (s ?? "").Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;").Replace("'", "&#39;");

    [GeneratedRegex(@"\{\{\s*([A-Za-z0-9_]+)\s*\}\}")]
    private static partial Regex Token();

    /// <summary>Các trường không có trong danh sách (sai chính tả) — báo lỗi khi lưu.</summary>
    public static List<string> Unknown(string text, IEnumerable<Field> fields)
    {
        var keys = fields.Select(f => f.Key).ToHashSet();
        return Token().Matches(text ?? "").Select(m => m.Groups[1].Value).Where(k => !keys.Contains(k)).Distinct().ToList();
    }

    /// <summary>Kiểm một bộ mẫu; trả thông báo lỗi đầu tiên hoặc null.</summary>
    public static string? Validate(IReadOnlyList<Template> list, IReadOnlyList<Field> fields)
    {
        if (list.Count > MaxLevels) return $"Tối đa {MaxLevels} mức thư.";
        if (list.Select(t => t.MinDays).Distinct().Count() != list.Count) return "Mỗi mức số ngày quá hạn chỉ một mẫu.";
        var html = fields.Where(f => f.Html).Select(f => f.Key).ToHashSet();
        foreach (var t in list)
        {
            var label = t.MinDays == 0 ? "Mẫu mặc định" : $"Mẫu từ {t.MinDays} ngày";
            if (t.MinDays is < 0 or > 3650) return $"{label}: số ngày quá hạn từ 0 đến 3650.";
            if (string.IsNullOrWhiteSpace(t.Subject) || t.Subject.Length > 300) return $"{label}: tiêu đề không được trống, tối đa 300 ký tự.";
            if (string.IsNullOrWhiteSpace(t.Body) || t.Body.Length > 20000) return $"{label}: nội dung không được trống, tối đa 20.000 ký tự.";
            var bad = Unknown(t.Subject + "\n" + t.Body, fields);
            if (bad.Count > 0) return $"{label}: không có trường {string.Join(", ", bad.Select(b => "{{" + b + "}}"))}.";
            var inSubject = Token().Matches(t.Subject).Select(m => m.Groups[1].Value).Where(html.Contains).ToList();
            if (inSubject.Count > 0) return $"{label}: tiêu đề không dùng được trường dạng bảng / khối ({string.Join(", ", inSubject.Select(b => "{{" + b + "}}"))}).";
        }
        return null;
    }

    /// <summary>Mẫu có "từ N ngày" lớn nhất ≤ số ngày quá hạn; không có → mẫu mặc định của phần mềm.</summary>
    public static Template Pick(IEnumerable<Template> list, int maxDaysOverdue, Template fallback)
        => list.Where(t => t.MinDays <= maxDaysOverdue).OrderByDescending(t => t.MinDays).FirstOrDefault() ?? fallback;

    public static string RenderSubject(string tpl, IReadOnlyDictionary<string, string> values)
        => Token().Replace(tpl, m => values.TryGetValue(m.Groups[1].Value, out var v) ? v : m.Value).Replace('\n', ' ').Trim();

    public static string RenderBody(string tpl, IReadOnlyDictionary<string, string> values, IReadOnlySet<string> htmlKeys)
    {
        var sb = new StringBuilder("<div style=\"font-family:Arial,Helvetica,sans-serif;font-size:14px;color:#222\">");
        var paragraphs = Regex.Split(tpl.Replace("\r\n", "\n").Trim(), @"\n[ \t]*\n");
        foreach (var raw in paragraphs)
        {
            var para = raw.Trim('\n');
            if (para.Trim().Length == 0) continue;
            // Đoạn chỉ gồm một trường khối (bảng, tài khoản, chữ ký) → chèn nguyên trong <div>, không bọc <p>.
            var only = Token().Match(para.Trim());
            if (only.Success && only.Length == para.Trim().Length && htmlKeys.Contains(only.Groups[1].Value))
            {
                var block = values.GetValueOrDefault(only.Groups[1].Value, "");
                if (block.Length > 0) sb.Append("<div style=\"margin:0 0 12px\">").Append(block).Append("</div>");
                continue;
            }
            var html = new StringBuilder();
            var last = 0;
            foreach (Match m in Token().Matches(para))
            {
                html.Append(Esc(para[last..m.Index]));
                var key = m.Groups[1].Value;
                html.Append(!values.TryGetValue(key, out var v) ? Esc(m.Value) : htmlKeys.Contains(key) ? v : Esc(v));
                last = m.Index + m.Length;
            }
            html.Append(Esc(para[last..]));
            sb.Append("<p>").Append(html.ToString().Replace("\n", "<br/>")).Append("</p>");
        }
        return sb.Append("</div>").ToString();
    }
}
