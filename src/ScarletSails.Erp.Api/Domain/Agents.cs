using System.Text.RegularExpressions;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <param name="Perms">Quyền người mà agent làm việc thay phải có.</param>
/// <param name="Modes">Mức tự động agent hỗ trợ; một mức = không cho chọn.</param>
public sealed record AgentInfo(string Code, string Name, string Description, string[] Perms, string[] Modes, int IntervalMinutes);

/// <summary>Agent tự động (252): danh sách, mức tự động, quy tắc chung. Agent không bao giờ tự duyệt, tự chuyển tiền, tự nộp tờ khai hay tự khoá sổ.</summary>
public static class AgentRules
{
    public const string Suggest = "suggest", Draft = "draft", Auto = "auto";
    public const string InvoiceFetch = "invoice-fetch", InvoicePost = "invoice-post", BankMatch = "bank-match", DebtCollect = "debt-collect", CloseReview = "close-review", TaxReview = "tax-review", CashWatch = "cash-watch", StockWatch = "stock-watch";

    public static readonly AgentInfo[] All =
    [
        new(InvoiceFetch, "Lấy hoá đơn", "Đọc hộp thư nhận hoá đơn, đưa tệp XML và PDF vào hộp hoá đơn đầu vào, bỏ hoá đơn trùng, báo thư chưa lấy được hoá đơn. Không ghi sổ.",
            [Perm.VoucherEdit], [Draft], 30),
        new(InvoicePost, "Kiểm tra, hạch toán hoá đơn mua", "Xét hoá đơn chưa hạch toán trong hộp hoá đơn đầu vào: mã số thuế, chữ ký số, nhà cung cấp rủi ro, trùng, lệch tiền; ghép mã hàng và đơn mua; lập hoá đơn mua nháp.",
            [Perm.VoucherEdit], [Suggest, Draft, Auto], 60),
        new(BankMatch, "Đối chiếu ngân hàng", "Khớp sao kê đã nhập với chứng từ trên sổ; tìm khách hàng, nhà cung cấp, hoá đơn cho dòng chưa khớp và đề xuất giấy báo có, báo nợ.",
            [Perm.VoucherEdit], [Suggest, Auto], 60),
        new(DebtCollect, "Thu hồi công nợ", "Xếp khách có khoản quá hạn theo mức cần nhắc, viết sẵn lời nhắn trong thư, theo dõi lời hẹn trả. Không tự gửi thư: bạn xem rồi mới gửi.",
            [Perm.ReportView], [Suggest], 1440),
        new(CloseReview, "Soát sổ, khoá kỳ", "Soát tháng trước và tháng này trước khi khoá sổ: nêu chứng từ gây lỗi, cách sửa, tài khoản biến động bất thường, hoá đơn dịch vụ còn thiếu. Không sửa số liệu, không khoá sổ.",
            [Perm.ReportView, Perm.VoucherView], [Suggest], 1440),
        new(TaxReview, "Thuế", "Nhắc lập và nộp tờ khai, soát thuế GTGT trước khi nộp, so tờ khai đã nộp với sổ sách để biết phải khai bổ sung, nhắc tiền thuế đến hạn. Không nộp tờ khai, không ghi sổ.",
            [Perm.ReportView, Perm.VoucherView], [Suggest], 1440),
        new(CashWatch, "Dòng tiền", "Báo trước ngày thiếu tiền và nguồn bù, đề xuất khoản nhà cung cấp nên trả trước, nhắc nợ vay đến hạn. Không chuyển tiền, không lập chứng từ.",
            [Perm.ReportView, Perm.VoucherView], [Suggest], 1440),
        new(StockWatch, "Tồn kho, đặt hàng", "Đề xuất đặt hàng theo nhà cung cấp, chuyển hàng giữa các kho, báo đơn mua trễ giao, lô sắp hết hạn, hàng tồn lâu, tồn âm. Bạn bấm mới lập đơn mua, phiếu chuyển kho nháp; không gửi đơn, không ghi sổ.",
            [Perm.ReportView, Perm.VoucherView], [Suggest], 1440),
    ];

    public static AgentInfo Get(string? code) => All.FirstOrDefault(a => a.Code == code) ?? throw new ErpException("Không có agent này.", 404);

    public static string DefaultMode(AgentInfo a) => a.Modes.Contains(Draft) ? Draft : a.Modes[0];

    /// <summary>Quyền người chịu quyền phải có; mức tự ghi sổ cần thêm quyền ghi sổ chứng từ.</summary>
    public static string[] PermsFor(AgentInfo a, string mode) => mode == Auto ? [.. a.Perms, Perm.VoucherPost] : a.Perms;

    public static string PermName(string perm) => perm switch
    {
        Perm.VoucherEdit => "lập, sửa chứng từ",
        Perm.VoucherPost => "ghi sổ chứng từ",
        Perm.VoucherView => "xem chứng từ",
        Perm.ReportView => "xem báo cáo",
        _ => perm,
    };

    public static string ModeName(string mode) => mode switch
    {
        Suggest => "Chỉ gợi ý",
        Auto => "Tự ghi sổ khi đủ điều kiện",
        _ => "Lập nháp",
    };

    public static void Validate(AgentInfo a, string mode, int minutes)
    {
        if (!a.Modes.Contains(mode)) throw new ErpException($"{a.Name}: mức tự động không hợp lệ.");
        if (minutes is < 5 or > 10080) throw new ErpException("Chu kỳ chạy từ 5 phút đến 7 ngày.");
    }

    public static string Cut(string? s, int max) => (s ?? "").Trim() is var t && t.Length > max ? t[..(max - 1)] + "…" : t;
}

/// <summary>Phân loại thư nhận hoá đơn và lấy đường dẫn để người dùng tự tải. Phần mềm không tự mở đường dẫn trong thư.</summary>
public static partial class InvoiceMailRules
{
    public const int MaxMessageBytes = 40 * 1024 * 1024;
    /// <summary>Số thư đọc tối đa mỗi lượt của một hộp thư.</summary>
    public const int BatchSize = 100;
    /// <summary>Số lần tự thử lại thư có hoá đơn chưa lưu được.</summary>
    public const int SaveRetries = 5;

    [GeneratedRegex(@"https?://[^\s""'<>\]\)]+", RegexOptions.IgnoreCase)]
    private static partial Regex Url();

    /// <summary>Thư nói về hoá đơn (tiêu đề hoặc nội dung có "hoá đơn", "invoice").</summary>
    public static bool MentionsInvoice(string? subject, string? body)
    {
        var s = BankRecon.Norm($"{subject} {(body is { Length: > 20000 } ? body[..20000] : body)}");
        return s.Contains("hoa don", StringComparison.Ordinal) || s.Contains("invoice", StringComparison.Ordinal);
    }

    /// <summary>Đường dẫn https / http trong thư, bỏ trùng và ảnh / mạng xã hội, tối đa <paramref name="take"/>.</summary>
    public static List<string> Links(string? text, string? html, int take = 5)
        => Url().Matches($"{text} {System.Net.WebUtility.HtmlDecode(html ?? "")}").Select(m => m.Value.TrimEnd('.', ',', ';'))
            .Where(u => u.Length <= 500 && Uri.TryCreate(u, UriKind.Absolute, out var x) && !Skip(x)).Distinct(StringComparer.OrdinalIgnoreCase).Take(take).ToList();

    private static bool Skip(Uri u)
        => Regex.IsMatch(u.AbsolutePath, @"\.(png|jpe?g|gif|svg|css|ico|woff2?)$", RegexOptions.IgnoreCase)
            || u.Host.EndsWith("w3.org", StringComparison.OrdinalIgnoreCase) || u.Host.EndsWith("facebook.com", StringComparison.OrdinalIgnoreCase)
            || u.Host.EndsWith("youtube.com", StringComparison.OrdinalIgnoreCase) || u.Host.EndsWith("zalo.me", StringComparison.OrdinalIgnoreCase);

    /// <summary>Hoá đơn có đúng là của đơn vị không: null = nhận; chuỗi = lý do không nhận.</summary>
    public static string? NotOurs(string? companyTax, string? buyerTax, string? sellerTax)
    {
        static string T(string? s) => (s ?? "").Replace(" ", "").Trim();
        if (T(companyTax) == "") return null;
        if (T(sellerTax) == T(companyTax)) return "hoá đơn do chính đơn vị xuất";
        if (T(buyerTax) == "") return "hoá đơn không ghi mã số thuế người mua";
        return T(buyerTax) == T(companyTax) ? null : $"hoá đơn của mã số thuế {T(buyerTax)}, không phải đơn vị";
    }

    /// <summary>Tình trạng thư theo số hoá đơn lấy được.</summary>
    public static string Status(int added, int duplicate, bool hasXmlInvoice, bool hasPdf, bool mentions, bool hasLinks)
        => added > 0 ? "invoice" : hasXmlInvoice ? (duplicate > 0 ? "duplicate" : "other") : !mentions ? "other" : hasPdf ? "pdf_only" : hasLinks ? "link" : "other";
}
