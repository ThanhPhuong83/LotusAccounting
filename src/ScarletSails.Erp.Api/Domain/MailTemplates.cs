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

    /// <summary>Trường thư nhắc khoản phải thu nội bộ (136) / phải thu khác (138).</summary>
    public static readonly Field[] OtherFields =
    [
        new("ten_doi_tuong", "Tên đối tượng"), new("ma_doi_tuong", "Mã đối tượng"), new("ngay", "Ngày nhắc"),
        new("loai_khoan", "Loại khoản (phải thu nội bộ / phải thu khác)"), new("tai_khoan", "Số hiệu TK"),
        new("tong_qua_han", "Tổng quá hạn"), new("so_khoan", "Số khoản quá hạn"), new("qua_han_lau_nhat", "Số ngày quá hạn lâu nhất"),
        new("tong_cong_no", "Tổng còn phải thu (gồm chưa đến hạn)"),
        new("ten_don_vi", "Tên đơn vị"), new("ma_so_thue", "Mã số thuế đơn vị"), new("dia_chi", "Địa chỉ đơn vị"), new("dien_thoai", "Điện thoại đơn vị"),
        new("email_don_vi", "Email đơn vị"),
        new("bang_khoan", "Bảng các khoản quá hạn", true), new("tai_khoan_nhan", "Tài khoản ngân hàng nhận tiền", true),
        new("chu_ky", "Khối ký tên đơn vị", true),
    ];

    public const string DefaultOtherSubject = "{{ten_don_vi}}: đề nghị thanh toán khoản {{loai_khoan}} quá hạn đến ngày {{ngay}}";

    public const string DefaultOtherBody = """
        Kính gửi {{ten_doi_tuong}},

        Theo sổ kế toán của {{ten_don_vi}} đến ngày {{ngay}}, các khoản {{loai_khoan}} dưới đây đã quá hạn thanh toán / hoàn trả:

        {{bang_khoan}}

        Kèm theo thư là biên bản đối chiếu (PDF) để Quý vị kiểm tra.

        Đề nghị Quý vị thu xếp thanh toán, hoàn trả hoặc báo lại kế hoạch xử lý các khoản trên. Nếu đã thanh toán, xin bỏ qua thư này và báo lại để chúng tôi đối chiếu.

        {{tai_khoan_nhan}}

        {{chu_ky}}
        """;

    public static readonly Template DefaultOther = new(0, DefaultOtherSubject, DefaultOtherBody);

    /// <summary>Trường thư nhắc nhà cung cấp giao hàng / xuất hoá đơn cho khoản đã trả trước (dư Nợ 331) quá hạn.</summary>
    public static readonly Field[] PrepayFields =
    [
        new("ten_ncc", "Tên nhà cung cấp"), new("ma_ncc", "Mã nhà cung cấp"), new("ngay", "Ngày nhắc"),
        new("tong_qua_han", "Tổng trả trước quá hạn"), new("so_khoan", "Số khoản quá hạn"), new("qua_han_lau_nhat", "Số ngày quá hạn lâu nhất"),
        new("tong_tra_truoc", "Tổng đã trả trước chưa nhận hoá đơn (gồm chưa đến hạn)"),
        new("ten_don_vi", "Tên đơn vị"), new("ma_so_thue", "Mã số thuế đơn vị"), new("dia_chi", "Địa chỉ đơn vị"), new("dien_thoai", "Điện thoại đơn vị"),
        new("email_don_vi", "Email đơn vị"),
        new("bang_tra_truoc", "Bảng các khoản trả trước quá hạn", true), new("chu_ky", "Khối ký tên đơn vị", true),
    ];

    public const string DefaultPrepaySubject = "{{ten_don_vi}}: đề nghị giao hàng / xuất hoá đơn cho khoản đã trả trước đến ngày {{ngay}}";

    public const string DefaultPrepayBody = """
        Kính gửi {{ten_ncc}},

        Theo sổ kế toán của {{ten_don_vi}} đến ngày {{ngay}}, chúng tôi đã trả trước cho Quý công ty {{so_khoan}} khoản đã quá hạn giao hàng / xuất hoá đơn nhưng chưa nhận được hàng hoá, dịch vụ hoặc hoá đơn tương ứng, tổng {{tong_qua_han}} đồng:

        {{bang_tra_truoc}}

        Đề nghị Quý công ty giao hàng / hoàn thành dịch vụ và xuất hoá đơn cho các khoản trên, hoặc hoàn trả số tiền đã nhận nếu không thực hiện được.

        Nếu Quý công ty đã giao hàng và xuất hoá đơn, xin gửi lại số hoá đơn để chúng tôi đối chiếu và bỏ qua thư này.

        {{chu_ky}}
        """;

    public static readonly Template DefaultPrepay = new(0, DefaultPrepaySubject, DefaultPrepayBody);

    /// <summary>Trường thư đề nghị nhà cung cấp gửi hoá đơn cho hàng đã nhận chưa có hoá đơn (117).</summary>
    public static readonly Field[] InvoiceFields =
    [
        new("ten_ncc", "Tên nhà cung cấp"), new("ma_ncc", "Mã nhà cung cấp"), new("ngay", "Ngày gửi"),
        new("so_khoan", "Số lần nhận hàng chưa có hoá đơn"), new("tong_tien_hang", "Tổng tiền hàng chưa có hoá đơn"), new("cho_lau_nhat", "Số ngày chờ lâu nhất"),
        new("ten_don_vi", "Tên đơn vị"), new("ma_so_thue", "Mã số thuế đơn vị"), new("dia_chi", "Địa chỉ đơn vị"), new("dien_thoai", "Điện thoại đơn vị"),
        new("email_don_vi", "Email đơn vị"),
        new("bang_hang", "Bảng hàng đã nhận chưa có hoá đơn", true), new("chu_ky", "Khối ký tên đơn vị", true),
    ];

    public const string DefaultInvoiceSubject = "{{ten_don_vi}}: đề nghị xuất hoá đơn cho hàng hoá, dịch vụ đã giao";

    public const string DefaultInvoiceBody = """
        Kính gửi {{ten_ncc}},

        {{ten_don_vi}} đã nhận hàng hoá, dịch vụ của Quý công ty nhưng đến ngày {{ngay}} chưa nhận được hoá đơn cho {{so_khoan}} lần giao hàng sau, tổng tiền hàng {{tong_tien_hang}} đồng (chưa thuế):

        {{bang_hang}}

        Đề nghị Quý công ty xuất hoá đơn và gửi cho chúng tôi để kịp kê khai thuế. Nếu đã xuất, xin gửi lại số hoá đơn để chúng tôi đối chiếu.

        {{chu_ky}}
        """;

    public static readonly Template DefaultInvoice = new(0, DefaultInvoiceSubject, DefaultInvoiceBody);

    /// <summary>Trường thư gửi hoá đơn điện tử cho người mua (133).</summary>
    public static readonly Field[] EInvoiceFields =
    [
        new("ten_khach_hang", "Tên khách hàng"), new("ma_khach_hang", "Mã khách hàng"), new("mau_so", "Mẫu số"), new("ky_hieu", "Ký hiệu"),
        new("so_hoa_don", "Số hoá đơn"), new("ngay_hoa_don", "Ngày hoá đơn"), new("tong_thanh_toan", "Tổng thanh toán"), new("loai_tien", "Loại tiền"),
        new("ma_tra_cuu", "Mã tra cứu"), new("ma_cqt", "Mã của cơ quan thuế"), new("loai_hoa_don", "Loại hoá đơn (gốc / thay thế / điều chỉnh)"),
        new("hoa_don_lien_quan", "Hoá đơn bị thay thế / điều chỉnh"), new("so_chung_tu", "Số chứng từ bán hàng"),
        new("ten_don_vi", "Tên đơn vị"), new("ma_so_thue", "Mã số thuế đơn vị"), new("dia_chi", "Địa chỉ đơn vị"), new("dien_thoai", "Điện thoại đơn vị"),
        new("email_don_vi", "Email đơn vị"), new("chu_ky", "Khối ký tên đơn vị", true),
    ];

    public const string DefaultEInvoiceSubject = "Hoá đơn điện tử {{mau_so}}{{ky_hieu}} số {{so_hoa_don}} — {{ten_don_vi}}";

    public const string DefaultEInvoiceBody = """
        Kính gửi {{ten_khach_hang}},

        {{ten_don_vi}} gửi Quý khách hoá đơn điện tử ký hiệu {{mau_so}}{{ky_hieu}}, số {{so_hoa_don}}, ngày {{ngay_hoa_don}}, tổng thanh toán {{tong_thanh_toan}} {{loai_tien}}.

        Mã tra cứu hoá đơn: {{ma_tra_cuu}}.

        Đính kèm bản thể hiện PDF và tệp XML của hoá đơn.

        {{chu_ky}}
        """;

    public static readonly Template DefaultEInvoice = new(0, DefaultEInvoiceSubject, DefaultEInvoiceBody);

    /// <summary>Trường thư gửi đơn mua hàng, đơn đặt hàng, báo giá (259).</summary>
    public static readonly Field[] OrderFields =
    [
        new("ten_doi_tuong", "Tên khách hàng / nhà cung cấp"), new("ma_doi_tuong", "Mã đối tượng"), new("nguoi_lien_he", "Người liên hệ"), new("loai", "Loại (đơn mua hàng / đơn đặt hàng / báo giá)"),
        new("so", "Số đơn"), new("ngay", "Ngày đơn"), new("tong_tien", "Tổng tiền"), new("loai_tien", "Loại tiền"), new("ngay_giao", "Ngày giao hàng"), new("hieu_luc_den", "Hiệu lực đến (báo giá)"),
        new("noi_dung", "Diễn giải"), new("yeu_cau", "Câu đề nghị theo loại đơn"),
        new("ten_don_vi", "Tên đơn vị"), new("ma_so_thue", "Mã số thuế đơn vị"), new("dia_chi", "Địa chỉ đơn vị"), new("dien_thoai", "Điện thoại đơn vị"),
        new("email_don_vi", "Email đơn vị"), new("chu_ky", "Khối ký tên đơn vị", true),
    ];

    public const string DefaultOrderSubject = "{{ten_don_vi}} — {{loai}} số {{so}} ngày {{ngay}}";

    public const string DefaultOrderBody = """
        Kính gửi {{ten_doi_tuong}},

        {{ten_don_vi}} gửi {{loai}} số {{so}} ngày {{ngay}}, tổng tiền {{tong_tien}} {{loai_tien}}. Ngày giao hàng: {{ngay_giao}}.

        {{yeu_cau}}

        Chi tiết trong tệp PDF đính kèm.

        {{chu_ky}}
        """;

    public static readonly Template DefaultOrder = new(0, DefaultOrderSubject, DefaultOrderBody);

    /// <summary>Trường thư yêu cầu báo giá gửi nhà cung cấp (260).</summary>
    public static readonly Field[] QuoteRequestFields =
    [
        new("ten_ncc", "Tên nhà cung cấp"), new("ma_ncc", "Mã nhà cung cấp"), new("nguoi_lien_he", "Người liên hệ"), new("so", "Số yêu cầu (số đề nghị mua)"), new("han_tra_loi", "Hạn trả lời"),
        new("ngay_can", "Ngày cần hàng"), new("dieu_khoan_thanh_toan", "Điều khoản thanh toán"), new("nguoi_gui", "Người gửi"),
        new("ten_don_vi", "Tên đơn vị"), new("ma_so_thue", "Mã số thuế đơn vị"), new("dia_chi", "Địa chỉ đơn vị"), new("dien_thoai", "Điện thoại đơn vị"),
        new("email_don_vi", "Email đơn vị"), new("chu_ky", "Khối ký tên đơn vị", true),
    ];

    public const string DefaultQuoteRequestSubject = "{{ten_don_vi}} — yêu cầu báo giá số {{so}}, trả lời trước {{han_tra_loi}}";

    public const string DefaultQuoteRequestBody = """
        Kính gửi {{ten_ncc}},

        {{ten_don_vi}} cần mua các mặt hàng trong tệp PDF đính kèm. Đề nghị Quý công ty gửi báo giá trước ngày {{han_tra_loi}}.

        Ngày cần hàng: {{ngay_can}}. Điều khoản thanh toán: {{dieu_khoan_thanh_toan}}.

        Báo giá xin ghi rõ đơn giá, thuế GTGT, ngày giao hàng và thời hạn hiệu lực. Quý công ty có thể điền vào mẫu đính kèm hoặc dùng mẫu báo giá của mình.

        {{chu_ky}}
        """;

    public static readonly Template DefaultQuoteRequest = new(0, DefaultQuoteRequestSubject, DefaultQuoteRequestBody);

    /// <summary>Một loại thư nhắc: mã lưu ở mail_templates.kind, tên, trường dùng được, mẫu mặc định của phần mềm.</summary>
    public sealed record Kind(string Key, string Title, Field[] Fields, Template Default);

    public const string DebtKind = "debt-reminder";
    public const string OtherKind = "other-reminder";
    public const string PrepayKind = "prepay-reminder";
    public const string InvoiceKind = "invoice-request";
    public const string EInvoiceKind = "einvoice";
    public const string OrderKind = "order";
    public const string QuoteRequestKind = "quote-request";

    public static readonly Kind[] Kinds =
    [
        new(DebtKind, "Thư nhắc nợ khách hàng (TK 131)", DebtFields, DefaultDebt),
        new(OtherKind, "Thư nhắc phải thu nội bộ / phải thu khác (TK 136, 138)", OtherFields, DefaultOther),
        new(PrepayKind, "Thư nhắc giao hàng / hoá đơn cho khoản trả trước (TK 331)", PrepayFields, DefaultPrepay),
        new(InvoiceKind, "Thư đề nghị gửi hoá đơn (hàng về chưa có hoá đơn)", InvoiceFields, DefaultInvoice),
        new(EInvoiceKind, "Thư gửi hoá đơn điện tử cho người mua", EInvoiceFields, DefaultEInvoice),
        new(OrderKind, "Thư gửi đơn mua hàng, đơn đặt hàng, báo giá", OrderFields, DefaultOrder),
        new(QuoteRequestKind, "Thư yêu cầu báo giá gửi nhà cung cấp", QuoteRequestFields, DefaultQuoteRequest),
    ];

    /// <summary>Loại thư theo mã; mã lạ → null.</summary>
    public static Kind? KindOf(string? key) => Kinds.FirstOrDefault(k => k.Key == key);

    /// <summary>Loại thư theo TK nhắc: 331x → trả trước, 136x / 138x → phải thu khác, còn lại (131x) → nhắc nợ khách hàng.</summary>
    public static Kind KindOfAccount(string account)
        => account.StartsWith("331", StringComparison.Ordinal) ? Kinds[2]
            : account.StartsWith("136", StringComparison.Ordinal) || account.StartsWith("138", StringComparison.Ordinal) ? Kinds[1] : Kinds[0];

    /// <summary>Tên loại khoản theo TK (thư phải thu khác).</summary>
    public static string OtherLabel(string account) => account.StartsWith("136", StringComparison.Ordinal) ? "phải thu nội bộ" : "phải thu khác";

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
