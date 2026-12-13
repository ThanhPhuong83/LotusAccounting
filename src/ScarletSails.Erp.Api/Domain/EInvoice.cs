using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

public sealed record EInvoiceParty(string Name, string? TaxCode, string? Address, string? Phone, string? Email, string? Contact);

/// <param name="Nature">Tính chất dòng (TChat): 1 = hàng hoá, dịch vụ; 3 = chiết khấu thương mại (số dương, trừ vào tổng — chiết khấu theo doanh số trừ trên
/// hoá đơn của lần mua cuối cùng / kỳ tiếp sau, Điều 19 NĐ 123/2020 sửa đổi bởi NĐ 70/2025).</param>
public sealed record EInvoiceLine(int LineNo, string? Code, string Name, string? Unit, decimal Quantity, decimal UnitPrice,
    decimal Amount, decimal DiscountRate, decimal DiscountAmount, decimal? VatRate, decimal VatAmount, int Nature = 1)
{
    public decimal Net => Amount - DiscountAmount;
    /// <summary>Thành tiền / thuế tính vào tổng hoá đơn: dòng chiết khấu thương mại mang dấu trừ.</summary>
    public decimal SignedNet => Nature == 3 ? -Net : Net;
    public decimal SignedVat => Nature == 3 ? -VatAmount : VatAmount;
}

/// <summary>Hoá đơn có liên quan: Kind "replace" (thay thế) hoặc "adjust" (điều chỉnh) cho hoá đơn đã phát hành.</summary>
public sealed record EInvoiceRelation(string Kind, string TemplateCode, string Serial, int InvoiceNo, DateTime IssueDate, string? Note = null)
{
    public string Label => $"mẫu số {TemplateCode}, ký hiệu {Serial}, số {InvoiceNo:00000000}, ngày {IssueDate.ToString("dd'/'MM'/'yyyy", CultureInfo.InvariantCulture)}";
}

public sealed record EInvoiceDoc(string TemplateCode, string Serial, int? InvoiceNo, DateTime IssueDate, string Currency, decimal ExchangeRate,
    string PaymentMethod, EInvoiceParty Seller, EInvoiceParty Buyer, IReadOnlyList<EInvoiceLine> Lines, string? Note,
    EInvoiceRelation? Related = null)
{
    public bool IsAdjustment => Related?.Kind == "adjust";
    public decimal TotalNet => Lines.Sum(l => l.SignedNet);
    public decimal TotalVat => Lines.Sum(l => l.SignedVat);
    /// <summary>Tổng chiết khấu thương mại: chiết khấu trên dòng hàng + các dòng chiết khấu thương mại.</summary>
    public decimal TotalDiscount => Lines.Sum(l => l.Nature == 3 ? l.Net : l.DiscountAmount);
    public decimal TotalPayment => TotalNet + TotalVat;
}

/// <summary>
/// Dựng và kiểm tra hoá đơn điện tử. XML theo bố cục định dạng chuẩn của cơ quan thuế (HDon / DLHDon / TTChung /
/// NDHDon / TToan, phiên bản 2.1.0). Khi nối nhà cung cấp thật phải đối chiếu lại với tài liệu kỹ thuật của họ:
/// phần chữ ký số (DSCKS) và mã cơ quan thuế (MCCQT) do nhà cung cấp/cơ quan thuế điền.
/// </summary>
public static class EInvoiceRules
{
    public const string FormatVersion = "2.1.0";
    private static readonly Regex TaxCode = new(@"^\d{10}(-\d{3})?$|^\d{12}$", RegexOptions.Compiled);
    // C = có mã CQT, K = không mã; 2 số năm; T/D/L/M/N/B/G/H = loại; 2 chữ do doanh nghiệp tự đặt.
    private static readonly Regex Serial = new(@"^[CK]\d{2}[TDLMNBGH][A-Z]{2}$", RegexOptions.Compiled);

    public static string RateLabel(decimal? rate) => rate is null ? "KCT" : rate.Value.ToString("0.##", CultureInfo.InvariantCulture) + "%";

    public static bool HasTaxAuthorityCode(string serial) => serial.StartsWith('C');

    /// <summary>Kiểm tra mẫu số / ký hiệu khi khai danh mục ký hiệu (130). Trả lỗi đầu tiên hoặc null.</summary>
    public static string? SeriesError(string? templateCode, string? serial)
    {
        if (templateCode is not ("1" or "2")) return "Mẫu số phải là 1 (HĐ GTGT) hoặc 2 (HĐ bán hàng).";
        if (serial is null || !Serial.IsMatch(serial)) return $"Ký hiệu hoá đơn \"{serial}\" không đúng dạng (VD: C26TAA — C/K, 2 số năm, loại, 2 chữ in hoa).";
        return null;
    }

    /// <summary>Năm của ký hiệu (2 số sau chữ C/K).</summary>
    public static int SeriesYear(string serial) => 2000 + int.Parse(serial.Substring(1, 2), CultureInfo.InvariantCulture);

    /// <summary>Trả về danh sách lỗi (rỗng = hợp lệ). Gom đủ lỗi để người dùng sửa một lần.</summary>
    public static List<string> Validate(EInvoiceDoc d)
    {
        var errs = new List<string>();
        if (d.TemplateCode is not ("1" or "2")) errs.Add("Ký hiệu mẫu số phải là 1 (HĐ GTGT) hoặc 2 (HĐ bán hàng).");
        if (!Serial.IsMatch(d.Serial)) errs.Add($"Ký hiệu hoá đơn \"{d.Serial}\" không đúng dạng (VD: C26TAA — C/K, 2 số năm, loại, 2 chữ in hoa).");
        else if (d.Serial.Substring(1, 2) != (d.IssueDate.Year % 100).ToString("00")) errs.Add($"Ký hiệu {d.Serial} không khớp năm phát hành {d.IssueDate.Year}.");
        if (string.IsNullOrWhiteSpace(d.Seller.Name)) errs.Add("Thiếu tên đơn vị bán (Hệ thống › Đơn vị).");
        if (string.IsNullOrWhiteSpace(d.Seller.TaxCode)) errs.Add("Thiếu mã số thuế đơn vị bán (Hệ thống › Đơn vị).");
        else if (!TaxCode.IsMatch(d.Seller.TaxCode.Trim())) errs.Add($"Mã số thuế đơn vị bán \"{d.Seller.TaxCode}\" không đúng dạng.");
        if (string.IsNullOrWhiteSpace(d.Seller.Address)) errs.Add("Thiếu địa chỉ đơn vị bán.");
        if (string.IsNullOrWhiteSpace(d.Buyer.Name)) errs.Add("Thiếu tên người mua.");
        if (!string.IsNullOrWhiteSpace(d.Buyer.TaxCode) && !TaxCode.IsMatch(d.Buyer.TaxCode.Trim()))
            errs.Add($"Mã số thuế người mua \"{d.Buyer.TaxCode}\" không đúng dạng (10 số, 10 số-3 số, hoặc 12 số).");
        if (!string.IsNullOrWhiteSpace(d.Buyer.TaxCode) && string.IsNullOrWhiteSpace(d.Buyer.Address)) errs.Add("Người mua có mã số thuế thì phải có địa chỉ.");
        if (d.Lines.Count == 0) errs.Add("Hoá đơn không có dòng hàng.");
        foreach (var l in d.Lines)
        {
            if (string.IsNullOrWhiteSpace(l.Name)) errs.Add($"Dòng {l.LineNo}: thiếu tên hàng hoá, dịch vụ.");
            if (l.Net < 0 && !d.IsAdjustment) errs.Add($"Dòng {l.LineNo}: thành tiền âm — dùng hoá đơn điều chỉnh thay vì dòng âm.");
            if (d.TemplateCode == "2" && l.VatAmount != 0) errs.Add($"Dòng {l.LineNo}: hoá đơn bán hàng (mẫu 2) không có thuế GTGT.");
            if (l.Nature == 3 && d.IsAdjustment) errs.Add($"Dòng {l.LineNo}: hoá đơn điều chỉnh không có dòng chiết khấu thương mại.");
        }
        // Chiết khấu trừ trên hoá đơn không vượt giá trị hàng hoá, dịch vụ ghi trên hoá đơn (theo từng thuế suất).
        foreach (var g in d.Lines.GroupBy(l => l.VatRate).Where(g => g.Any(l => l.Nature == 3)))
            if (g.Sum(l => l.SignedNet) < 0)
                errs.Add($"Chiết khấu thương mại thuế suất {RateLabel(g.Key)} vượt giá trị hàng hoá, dịch vụ cùng thuế suất trên hoá đơn.");
        if (d.IsAdjustment)
        {
            // Điều chỉnh tăng: mọi dòng dương; điều chỉnh giảm: mọi dòng âm (ghi dấu âm).
            if (d.TotalPayment == 0) errs.Add("Hoá đơn điều chỉnh phải có số tiền điều chỉnh.");
            else if (d.Lines.Any(l => Math.Sign(l.Net) != 0 && Math.Sign(l.Net) != Math.Sign(d.TotalPayment)))
                errs.Add("Hoá đơn điều chỉnh chỉ điều chỉnh cùng một chiều (cùng tăng hoặc cùng giảm).");
        }
        else if (d.TotalPayment <= 0) errs.Add("Tổng tiền thanh toán phải lớn hơn 0.");
        if (d.Related is { } r)
        {
            if (r.Kind is not ("replace" or "adjust")) errs.Add("Loại hoá đơn liên quan không hợp lệ.");
            if (d.IssueDate.Date < r.IssueDate.Date) errs.Add($"Ngày lập phải từ ngày hoá đơn bị {(r.Kind == "replace" ? "thay thế" : "điều chỉnh")} ({r.IssueDate.ToString("dd'/'MM'/'yyyy", CultureInfo.InvariantCulture)}).");
        }
        if (d.Currency != "VND" && d.ExchangeRate <= 0) errs.Add("Thiếu tỷ giá.");
        return errs;
    }

    public static XDocument BuildXml(EInvoiceDoc d)
    {
        var md = d.Currency == "VND" ? 0 : 2;   // tiền theo loại tiền: VND không số lẻ, ngoại tệ 2 số lẻ
        static string N(decimal v, int dec = 0) => decimal.Round(v, dec, MidpointRounding.AwayFromZero).ToString(dec == 0 ? "0" : "0.###", CultureInfo.InvariantCulture);
        static XElement? Opt(string name, string? v) => string.IsNullOrWhiteSpace(v) ? null : new XElement(name, v.Trim());

        var items = d.Lines.Select((l, i) => new XElement("HHDVu",
            new XElement("TChat", l.Nature),   // 1 = hàng hoá, dịch vụ (chiết khấu trên dòng đã trừ); 3 = chiết khấu thương mại
            new XElement("STT", i + 1),
            Opt("MHHDVu", l.Code),
            new XElement("THHDVu", l.Name.Trim()),
            Opt("DVTinh", l.Unit),
            new XElement("SLuong", N(l.Quantity, 3)),
            new XElement("DGia", N(l.UnitPrice, 2)),
            new XElement("TLCKhau", N(l.DiscountRate, 2)),
            new XElement("STCKhau", N(l.DiscountAmount, md)),
            new XElement("ThTien", N(l.Net, md)),
            d.TemplateCode == "1" ? new XElement("TSuat", RateLabel(l.VatRate)) : null));

        var byRate = d.Lines.GroupBy(l => l.VatRate).OrderBy(g => g.Key ?? -1)
            .Select(g => new XElement("LTSuat",
                new XElement("TSuat", RateLabel(g.Key)),
                new XElement("ThTien", N(g.Sum(l => l.SignedNet), md)),
                new XElement("TThue", N(g.Sum(l => l.SignedVat), md))));

        var dlhdon = new XElement("DLHDon", new XAttribute("Id", "data"),
            new XElement("TTChung",
                new XElement("PBan", FormatVersion),
                new XElement("THDon", d.TemplateCode == "1" ? "Hóa đơn giá trị gia tăng" : "Hóa đơn bán hàng"),
                new XElement("KHMSHDon", d.TemplateCode),
                new XElement("KHHDon", d.Serial),
                new XElement("SHDon", d.InvoiceNo?.ToString(CultureInfo.InvariantCulture) ?? ""),
                new XElement("NLap", d.IssueDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
                new XElement("DVTTe", d.Currency),
                new XElement("TGia", N(d.Currency == "VND" ? 1 : d.ExchangeRate, 2)),
                new XElement("HTTToan", d.PaymentMethod),
                new XElement("MSTTCGP", ""),
                // Thông tin hoá đơn liên quan (thay thế: TCHDon 1, điều chỉnh: 2; LHDCLQuan 1 = HĐĐT theo Nghị định 123).
                d.Related is { } rel
                    ? new XElement("TTHDLQuan",
                        new XElement("TCHDon", rel.Kind == "replace" ? 1 : 2),
                        new XElement("LHDCLQuan", 1),
                        new XElement("KHMSHDCLQuan", rel.TemplateCode),
                        new XElement("KHHDCLQuan", rel.Serial),
                        new XElement("SHDCLQuan", rel.InvoiceNo.ToString("00000000", CultureInfo.InvariantCulture)),
                        new XElement("NLHDCLQuan", rel.IssueDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
                        Opt("GChu", rel.Note))
                    : null),
            new XElement("NDHDon",
                new XElement("NBan",
                    new XElement("Ten", d.Seller.Name.Trim()),
                    new XElement("MST", d.Seller.TaxCode?.Trim()),
                    new XElement("DChi", d.Seller.Address?.Trim()),
                    Opt("SDThoai", d.Seller.Phone),
                    Opt("DCTDTu", d.Seller.Email)),
                new XElement("NMua",
                    new XElement("Ten", d.Buyer.Name.Trim()),
                    Opt("MST", d.Buyer.TaxCode),
                    Opt("DChi", d.Buyer.Address),
                    Opt("HVTNMHang", d.Buyer.Contact),
                    Opt("SDThoai", d.Buyer.Phone),
                    Opt("DCTDTu", d.Buyer.Email)),
                new XElement("DSHHDVu", items),
                new XElement("TToan",
                    d.TemplateCode == "1" ? new XElement("THTTLTSuat", byRate) : null,
                    new XElement("TgTCThue", N(d.TotalNet, md)),
                    new XElement("TgTThue", N(d.TotalVat, md)),
                    new XElement("TTCKTMai", N(d.TotalDiscount, md)),
                    new XElement("TgTTTBSo", N(d.TotalPayment, md)),
                    new XElement("TgTTTBChu", VnWords.Amount(d.TotalPayment, d.Currency)))),
            Opt("GChu", d.Note));

        return new XDocument(new XDeclaration("1.0", "UTF-8", null),
            new XElement("HDon", dlhdon, new XElement("MCCQT"), new XElement("DSCKS", new XElement("NBan"), new XElement("CCKSKhac"))));
    }

    public static string ToText(XDocument x)
    {
        using var ms = new MemoryStream();
        using (var w = System.Xml.XmlWriter.Create(ms, new System.Xml.XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = true }))
            x.Save(w);
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    public static string Sha256(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
}

/// <summary>Đọc số tiền bằng chữ tiếng Việt (cùng quy tắc với bản in trên web).</summary>
public static class VnWords
{
    private static readonly string[] Digits = ["không", "một", "hai", "ba", "bốn", "năm", "sáu", "bảy", "tám", "chín"];
    private static readonly string[] Units = ["", " nghìn", " triệu", " tỷ", " nghìn tỷ", " triệu tỷ"];

    private static string Triple(int n, bool full)
    {
        int h = n / 100, t = n % 100 / 10, u = n % 10;
        var o = new List<string>();
        if (full || h > 0) o.Add(Digits[h] + " trăm");
        if (t > 1)
        {
            o.Add(Digits[t] + " mươi");
            if (u == 1) o.Add("mốt"); else if (u == 4) o.Add("tư"); else if (u == 5) o.Add("lăm"); else if (u > 0) o.Add(Digits[u]);
        }
        else if (t == 1)
        {
            o.Add("mười");
            if (u == 5) o.Add("lăm"); else if (u > 0) o.Add(Digits[u]);
        }
        else if (u > 0)
        {
            if (full || h > 0) o.Add("linh");
            o.Add(Digits[u]);
        }
        return string.Join(' ', o);
    }

    public static string Number(decimal value)
    {
        var n = (long)decimal.Round(Math.Abs(value), 0, MidpointRounding.AwayFromZero);
        if (n == 0) return "Không";
        var groups = new List<int>();
        while (n > 0) { groups.Add((int)(n % 1000)); n /= 1000; }
        var parts = new List<string>();
        for (var i = groups.Count - 1; i >= 0; i--)
        {
            if (groups[i] == 0) continue;
            parts.Add(Triple(groups[i], i < groups.Count - 1) + Units[i]);
        }
        var s = Regex.Replace(string.Join(' ', parts), @"\s+", " ").Trim();
        return (value < 0 ? "Âm " : "") + char.ToUpper(s[0]) + s[1..];
    }

    public static string Amount(decimal value, string currency = "VND") => currency switch
    {
        "VND" => Number(value) + " đồng chẵn.",
        "USD" => Number(decimal.Truncate(value)) + " đô la Mỹ" + Cents(value) + ".",
        _ => Number(decimal.Truncate(value)) + " " + currency + Cents(value) + ".",
    };

    private static string Cents(decimal v)
    {
        var c = (int)decimal.Round((Math.Abs(v) - decimal.Truncate(Math.Abs(v))) * 100);
        return c == 0 ? "" : " và " + Number(c).ToLowerInvariant() + " xen";
    }
}


// ================================================================ Lớp kết nối nhà cung cấp

/// <summary>Một kết nối tới nhà cung cấp HĐĐT (170). Secret: mật khẩu đọc từ biến môi trường trên máy chủ, không lưu CSDL.</summary>
/// <param name="SupplierTaxCode">MST đơn vị / chi nhánh khai trên hệ thống nhà cung cấp (trống = MST đơn vị bán trên hoá đơn).</param>
/// <param name="TimeoutSeconds">Thời gian chờ mỗi lần gọi.</param>
public sealed record EInvoiceConnection(string Environment, string? ApiUrl, string? Username, string? Secret,
    string? SupplierTaxCode = null, int TimeoutSeconds = 90, string? SecretEnv = null);

/// <summary>Hoá đơn đã phát hành, nhìn từ phía nhà cung cấp (số / mẫu / thời điểm lập theo hệ thống của họ).</summary>
public sealed record EInvoiceRef(string? ProviderRef, string? TransactionUuid, string TemplateCode, string Serial, int? InvoiceNo,
    string? ProviderInvoiceNo, string? ProviderTemplate, DateTimeOffset? IssuedAt, string? SupplierTaxCode = null);

/// <param name="TransactionUuid">Mã giao dịch duy nhất của lần phát hành — gửi lại cùng mã thì nhà cung cấp không lập hoá đơn thứ hai.</param>
/// <param name="ProviderTemplate">Mã mẫu hoá đơn khai trên hệ thống nhà cung cấp (theo ký hiệu).</param>
/// <param name="ProviderInvoiceType">Loại hoá đơn trên hệ thống nhà cung cấp (trống = ký hiệu mẫu số).</param>
/// <param name="IssuedAt">Thời điểm lập gửi nhà cung cấp (số hoá đơn tăng theo thời điểm).</param>
/// <param name="Related">Hoá đơn bị thay thế / điều chỉnh theo hệ thống nhà cung cấp.</param>
/// <param name="AgreementDesc">Văn bản thoả thuận giữa người bán và người mua về việc thay thế / điều chỉnh.</param>
public sealed record EInvoiceIssueRequest(EInvoiceDoc Doc, string Xml, int SuggestedNo, EInvoiceConnection Connection,
    string? TransactionUuid = null, string? ProviderTemplate = null, string? ProviderInvoiceType = null, DateTimeOffset? IssuedAt = null,
    EInvoiceRef? Related = null, string? AgreementDesc = null, DateTime? AgreementDate = null, bool Paid = false);

/// <summary>Kết quả từ nhà cung cấp. Status: sent (đã gửi, chờ kết quả) | issued (đã cấp số, ký) | accepted (CQT đã cấp mã) | unchanged.</summary>
public sealed record EInvoiceIssueResult(string Status, int? InvoiceNo, DateTime? IssueDate, string? LookupCode, string? TaxAuthCode,
    string? ProviderRef, string? SignedXml, string? Message, string? ProviderInvoiceNo = null, DateTimeOffset? IssuedAt = null);

public sealed record EInvoiceCancelRequest(EInvoiceRef Invoice, string Reason, string? AgreementDesc, DateTime? AgreementDate);

/// <summary>
/// Mỗi nhà cung cấp HĐĐT (tổ chức cung cấp dịch vụ hoá đơn điện tử) là một lớp cài đặt giao diện này. Nhà cung cấp ký số (HSM / ký từ xa)
/// và truyền cơ quan thuế. Lỗi nghiệp vụ của nhà cung cấp → ném ErpException với thông báo đọc được; hoá đơn chuyển trạng thái "error".
/// Lỗi đường truyền (hết thời gian chờ, mất kết nối) → <see cref="EInvoiceUncertainException"/>: chưa biết hoá đơn đã lập hay chưa.
/// </summary>
public interface IEInvoiceProvider
{
    string Code { get; }
    string Name { get; }
    /// <summary>Chỉ dùng được ở môi trường thử (giả lập).</summary>
    bool TestOnly { get; }
    /// <summary>Bắt buộc khai mã mẫu trên hệ thống nhà cung cấp cho từng ký hiệu.</summary>
    bool NeedsProviderTemplate => false;
    /// <summary>Thay thế / điều chỉnh / huỷ bắt buộc có văn bản thoả thuận (tên + ngày).</summary>
    bool NeedsAgreement => false;
    /// <summary>Gợi ý địa chỉ API (lấy từ tài liệu của nhà cung cấp) — chỉ để hiển thị, không tự điền.</summary>
    string? ApiUrlHint => null;
    Task<EInvoiceIssueResult> IssueAsync(EInvoiceIssueRequest req, CancellationToken ct);
    /// <summary>Tìm hoá đơn theo mã giao dịch (đã lập ở lần gửi trước mà chưa nhận được kết quả?). null = chưa có.</summary>
    Task<EInvoiceIssueResult?> FindAsync(EInvoiceRef inv, EInvoiceConnection conn, CancellationToken ct) => Task.FromResult<EInvoiceIssueResult?>(null);
    Task<EInvoiceIssueResult> GetStatusAsync(EInvoiceRef inv, EInvoiceConnection conn, CancellationToken ct);
    Task CancelAsync(EInvoiceCancelRequest req, EInvoiceConnection conn, CancellationToken ct);
    /// <summary>Tệp XML hoá đơn đã ký (có chữ ký số, mã cơ quan thuế) do nhà cung cấp lưu. null = không hỗ trợ / chưa có.</summary>
    Task<string?> GetSignedXmlAsync(EInvoiceRef inv, EInvoiceConnection conn, CancellationToken ct) => Task.FromResult<string?>(null);
    /// <summary>Bản thể hiện PDF theo mẫu của nhà cung cấp. null = không hỗ trợ / chưa có (phần mềm tự dựng PDF từ XML).</summary>
    Task<byte[]?> GetPdfAsync(EInvoiceRef inv, EInvoiceConnection conn, CancellationToken ct) => Task.FromResult<byte[]?>(null);
    /// <summary>Có ghi nhận trạng thái thanh toán của hoá đơn trên hệ thống nhà cung cấp.</summary>
    bool SupportsPaymentStatus => false;
    Task SetPaymentStatusAsync(EInvoiceRef inv, bool paid, EInvoiceConnection conn, CancellationToken ct)
        => throw new ErpException("Nhà cung cấp không hỗ trợ cập nhật trạng thái thanh toán.");
    /// <summary>Thử kết nối (đăng nhập). Lỗi → ErpException.</summary>
    Task<string> TestAsync(EInvoiceConnection conn, CancellationToken ct) => Task.FromResult("Không cần kết nối.");
}

/// <summary>Lỗi đường truyền khi gửi phát hành: không rõ nhà cung cấp đã lập hoá đơn chưa — phát hành lại sẽ tra theo mã giao dịch trước.</summary>
public sealed class EInvoiceUncertainException(string message) : ErpException(message, 502);

public sealed class NoEInvoiceProvider : IEInvoiceProvider
{
    public string Code => "none";
    public string Name => "Chưa kết nối";
    public bool TestOnly => false;
    private static ErpException NotConnected() => new("Chưa chọn nhà cung cấp hoá đơn điện tử — vào Bán hàng › Kết nối nhà cung cấp hoá đơn điện tử.");
    public Task<EInvoiceIssueResult> IssueAsync(EInvoiceIssueRequest req, CancellationToken ct) => throw NotConnected();
    public Task<EInvoiceIssueResult> GetStatusAsync(EInvoiceRef inv, EInvoiceConnection conn, CancellationToken ct) => throw NotConnected();
    public Task CancelAsync(EInvoiceCancelRequest req, EInvoiceConnection conn, CancellationToken ct) => throw NotConnected();
    public Task<string> TestAsync(EInvoiceConnection conn, CancellationToken ct) => throw NotConnected();
}

/// <summary>
/// Giả lập để chạy thử quy trình (cấp số tăng dần theo ký hiệu, mã tra cứu ngẫu nhiên). KHÔNG gửi đi đâu, KHÔNG có giá trị pháp lý;
/// chỉ chạy ở môi trường "test".
/// </summary>
public sealed class SandboxEInvoiceProvider : IEInvoiceProvider
{
    public string Code => "sandbox";
    public string Name => "Giả lập (chạy thử, không có giá trị pháp lý)";
    public bool TestOnly => true;

    public Task<EInvoiceIssueResult> IssueAsync(EInvoiceIssueRequest req, CancellationToken ct)
    {
        var lookup = "GL" + Convert.ToHexString(RandomNumberGenerator.GetBytes(5));
        var cqt = EInvoiceRules.HasTaxAuthorityCode(req.Doc.Serial) ? "GL" + Convert.ToHexString(RandomNumberGenerator.GetBytes(15)) : null;
        return Task.FromResult(new EInvoiceIssueResult(cqt is null ? "issued" : "accepted", req.SuggestedNo, req.Doc.IssueDate, lookup, cqt,
            "sandbox-" + Guid.NewGuid().ToString("N")[..12], null, "Giả lập: đã cấp số " + req.SuggestedNo + "."));
    }

    public Task<EInvoiceIssueResult> GetStatusAsync(EInvoiceRef inv, EInvoiceConnection conn, CancellationToken ct)
        => Task.FromResult(new EInvoiceIssueResult("unchanged", null, null, null, null, inv.ProviderRef, null, "Giả lập: trạng thái không đổi."));

    public Task CancelAsync(EInvoiceCancelRequest req, EInvoiceConnection conn, CancellationToken ct) => Task.CompletedTask;

    /// <summary>Giả lập: nhận trạng thái thanh toán, không gửi đi đâu (để chạy thử quy trình đồng bộ thanh toán).</summary>
    public bool SupportsPaymentStatus => true;
    public Task SetPaymentStatusAsync(EInvoiceRef inv, bool paid, EInvoiceConnection conn, CancellationToken ct) => Task.CompletedTask;
}

public static class EInvoiceProviders
{
    public static readonly IReadOnlyList<IEInvoiceProvider> All = [new NoEInvoiceProvider(), new SandboxEInvoiceProvider(), new ViettelSInvoiceProvider()];

    public static IEInvoiceProvider Get(string code) => All.FirstOrDefault(p => p.Code == code) ?? throw new ErpException($"Không có nhà cung cấp \"{code}\".");
}
