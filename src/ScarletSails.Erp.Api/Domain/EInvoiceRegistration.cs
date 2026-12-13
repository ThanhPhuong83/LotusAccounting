using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Một chứng thư số khai trên tờ khai 01/ĐKTĐ-HĐĐT. Action: add (thêm mới), extend (gia hạn), stop (ngừng sử dụng).</summary>
public sealed record EInvoiceCertificate(string Issuer, string Serial, DateTime From, DateTime To, string Action = "add");

/// <summary>Tờ khai đăng ký / thay đổi thông tin sử dụng hoá đơn điện tử (mẫu 01/ĐKTĐ-HĐĐT).</summary>
public sealed record EInvoiceRegistrationDoc(
    string Kind, DateTime RegDate, string CompanyName, string? TaxCode, string? TaxOfficeCode, string? TaxOfficeName,
    string? ContactName, string? ContactAddress, string? ContactEmail, string? ContactPhone, string? Place, string? Signer,
    bool WithCode, bool WithoutCode, bool CashRegister, string? SendMethod, string? DataMode,
    IReadOnlyList<string> InvoiceTypes, IReadOnlyList<EInvoiceCertificate> Certificates);

/// <summary>
/// Kiểm tra và dựng XML tờ khai 01/ĐKTĐ-HĐĐT. Bố cục theo định dạng dữ liệu trao đổi với cơ quan thuế (TKhai / DLTKhai / TTChung / NDTKhai);
/// phần ký số (DSCKS) do phần mềm ký / nhà cung cấp điền. Phải đối chiếu tài liệu kỹ thuật hiện hành của cơ quan thuế / nhà cung cấp trước khi nộp thật.
/// </summary>
public static class EInvoiceRegistrationRules
{
    public const string FormCode = "01/ĐKTĐ-HĐĐT";
    public const string FormName = "Tờ khai đăng ký/thay đổi thông tin sử dụng hóa đơn điện tử";

    /// <summary>Loại hoá đơn sử dụng → thẻ XML.</summary>
    public static readonly IReadOnlyDictionary<string, (string Tag, string Label)> InvoiceTypes = new Dictionary<string, (string, string)>
    {
        ["vat"] = ("HDGTGT", "Hoá đơn giá trị gia tăng"),
        ["sales"] = ("HDBHang", "Hoá đơn bán hàng"),
        ["public_asset"] = ("HDBTSCong", "Hoá đơn bán tài sản công"),
        ["reserve"] = ("HDBHDTQGia", "Hoá đơn bán hàng dự trữ quốc gia"),
        ["other"] = ("HDKhac", "Các loại hoá đơn khác"),
        ["voucher"] = ("CTu", "Chứng từ được quản lý như hoá đơn"),
    };

    public static readonly IReadOnlyDictionary<string, string> CertActions = new Dictionary<string, string>
    {
        ["add"] = "Thêm mới", ["extend"] = "Gia hạn", ["stop"] = "Ngừng sử dụng",
    };

    private static readonly Regex TaxCode = new(@"^\d{10}(-\d{3})?$|^\d{12}$", RegexOptions.Compiled);
    private static readonly Regex Email = new(@"^[^@\s]+@[^@\s]+\.[^@\s]+$", RegexOptions.Compiled);

    /// <summary>Lỗi của tờ khai (rỗng = hợp lệ để gửi). Gom đủ lỗi để sửa một lần.</summary>
    public static List<string> Validate(EInvoiceRegistrationDoc d)
    {
        var errs = new List<string>();
        if (d.Kind is not ("new" or "change")) errs.Add("Loại tờ khai phải là đăng ký mới hoặc thay đổi thông tin.");
        if (string.IsNullOrWhiteSpace(d.TaxCode) || !TaxCode.IsMatch(d.TaxCode.Trim())) errs.Add("Mã số thuế của đơn vị chưa có hoặc không đúng dạng (Hệ thống › Đơn vị).");
        if (string.IsNullOrWhiteSpace(d.TaxOfficeName)) errs.Add("Chưa có cơ quan thuế quản lý (Thuế › Khai thuế › Thông tin cơ quan thuế).");
        if (string.IsNullOrWhiteSpace(d.ContactName)) errs.Add("Chưa nhập người liên hệ.");
        if (string.IsNullOrWhiteSpace(d.ContactAddress)) errs.Add("Chưa nhập địa chỉ liên hệ.");
        if (string.IsNullOrWhiteSpace(d.ContactEmail) || !Email.IsMatch(d.ContactEmail.Trim())) errs.Add("Thư điện tử liên hệ chưa có hoặc không đúng dạng.");
        if (string.IsNullOrWhiteSpace(d.ContactPhone)) errs.Add("Chưa nhập điện thoại liên hệ.");
        if (string.IsNullOrWhiteSpace(d.Signer)) errs.Add("Chưa nhập người ký tờ khai (người đại diện theo pháp luật).");
        if (!d.WithCode && !d.WithoutCode && !d.CashRegister) errs.Add("Chọn ít nhất một hình thức hoá đơn (có mã, không mã, có mã từ máy tính tiền).");
        if (d.WithoutCode)
        {
            if (d.SendMethod is not ("direct" or "provider")) errs.Add("Hoá đơn không mã: chọn cách gửi dữ liệu (trực tiếp đến cơ quan thuế hoặc qua tổ chức cung cấp dịch vụ).");
            if (d.DataMode is not ("full" or "summary")) errs.Add("Hoá đơn không mã: chọn phương thức chuyển dữ liệu (đầy đủ từng hoá đơn hoặc bảng tổng hợp).");
        }
        if (d.InvoiceTypes.Count == 0) errs.Add("Chọn ít nhất một loại hoá đơn sử dụng.");
        foreach (var t in d.InvoiceTypes.Where(t => !InvoiceTypes.ContainsKey(t))) errs.Add($"Loại hoá đơn \"{t}\" không hợp lệ.");
        if (d.Certificates.Count == 0) errs.Add("Khai ít nhất một chứng thư số dùng để ký hoá đơn.");
        for (var i = 0; i < d.Certificates.Count; i++)
        {
            var c = d.Certificates[i];
            var n = $"Chứng thư số dòng {i + 1}";
            if (string.IsNullOrWhiteSpace(c.Issuer)) errs.Add($"{n}: chưa nhập tổ chức cung cấp chứng thư.");
            if (string.IsNullOrWhiteSpace(c.Serial)) errs.Add($"{n}: chưa nhập số sê-ri.");
            if (c.To.Date < c.From.Date) errs.Add($"{n}: ngày hết hạn trước ngày bắt đầu.");
            if (!CertActions.ContainsKey(c.Action)) errs.Add($"{n}: hình thức đăng ký phải là thêm mới, gia hạn hoặc ngừng sử dụng.");
            else if (c.Action != "stop" && c.To.Date < d.RegDate.Date) errs.Add($"{n}: chứng thư đã hết hạn — gia hạn chứng thư hoặc khai ngừng sử dụng.");
        }
        if (d.Certificates.GroupBy(c => c.Serial.Trim().ToUpperInvariant()).Any(g => g.Count() > 1)) errs.Add("Có chứng thư số khai trùng số sê-ri.");
        return errs;
    }

    /// <summary>
    /// Cảnh báo lệch giữa tờ khai đã được chấp nhận và ký hiệu đang dùng: ký hiệu C (có mã) / K (không mã) phải thuộc hình thức đã đăng ký;
    /// loại hoá đơn (mẫu 1 GTGT / 2 bán hàng) phải đã đăng ký.
    /// </summary>
    public static List<string> SeriesWarnings(EInvoiceRegistrationDoc? accepted, IEnumerable<(string Template, string Serial)> activeSeries)
    {
        var warns = new List<string>();
        var series = activeSeries.ToList();
        if (accepted is null)
        {
            if (series.Count > 0) warns.Add("Chưa có tờ khai 01/ĐKTĐ-HĐĐT được cơ quan thuế chấp nhận — chỉ dùng hoá đơn điện tử sau khi được chấp nhận.");
            return warns;
        }
        foreach (var (t, s) in series)
        {
            if (s.StartsWith('C') && !accepted.WithCode && !accepted.CashRegister) warns.Add($"Ký hiệu {t}{s} là hoá đơn có mã nhưng tờ khai đã chấp nhận không đăng ký hình thức có mã.");
            if (s.StartsWith('K') && !accepted.WithoutCode) warns.Add($"Ký hiệu {t}{s} là hoá đơn không mã nhưng tờ khai đã chấp nhận không đăng ký hình thức không mã.");
            var type = t == "1" ? "vat" : "sales";
            if (!accepted.InvoiceTypes.Contains(type)) warns.Add($"Ký hiệu {t}{s} là {InvoiceTypes[type].Label.ToLowerInvariant()} nhưng tờ khai chưa đăng ký loại hoá đơn này.");
        }
        return warns;
    }

    /// <summary>
    /// Phiên bản thông điệp tờ khai: chưa đối chiếu với định dạng 2.1.1 (QĐ 1233/QĐ-CT) và mẫu 01/ĐKTĐ-HĐĐT của Thông tư 91/2026/TT-BTC — giữ 2.1.0
    /// (cơ quan thuế nhận đến hết 31/12/2026). Xem TODO_AI ERP-EINVOICE-MGMT.
    /// </summary>
    public const string FormatVersion = "2.1.0";

    private static string D(DateTime d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static XElement Flag(string name, bool v) => new(name, v ? 1 : 0);
    private static XElement? Opt(string name, string? v) => string.IsNullOrWhiteSpace(v) ? null : new XElement(name, v.Trim());

    public static XDocument BuildXml(EInvoiceRegistrationDoc d)
    {
        var tt = new XElement("TTChung",
            new XElement("PBan", FormatVersion),
            new XElement("MSo", FormCode),
            new XElement("Ten", FormName),
            new XElement("HThuc", d.Kind == "new" ? 1 : 2),
            new XElement("TNNT", d.CompanyName.Trim()),
            new XElement("MST", d.TaxCode?.Trim()),
            Opt("CQTQLy", d.TaxOfficeName),
            Opt("MCQTQLy", d.TaxOfficeCode),
            Opt("NLHe", d.ContactName),
            Opt("DCLHe", d.ContactAddress),
            Opt("DCTDTu", d.ContactEmail),
            Opt("DTLHe", d.ContactPhone),
            Opt("DDanh", d.Place),
            new XElement("NLap", D(d.RegDate)));
        var nd = new XElement("NDTKhai",
            new XElement("HTHDon", Flag("CMa", d.WithCode), Flag("KCMa", d.WithoutCode), Flag("CMTMTTien", d.CashRegister)),
            new XElement("HTGDLHDDT",
                Flag("CDLTTDCQT", d.WithoutCode && d.SendMethod == "direct"),
                Flag("CDLQTCTN", d.WithoutCode && d.SendMethod == "provider")),
            new XElement("PThuc", Flag("CDDu", d.WithoutCode && d.DataMode == "full"), Flag("CBTHop", d.WithoutCode && d.DataMode == "summary")),
            new XElement("LHDSDung", InvoiceTypes.Select(kv => Flag(kv.Value.Tag, d.InvoiceTypes.Contains(kv.Key)))),
            new XElement("DSCTSSDung", d.Certificates.Select((c, i) => new XElement("CTS",
                new XElement("STT", i + 1),
                new XElement("TTChuc", c.Issuer.Trim()),
                new XElement("Seri", c.Serial.Trim()),
                new XElement("TNgay", D(c.From)),
                new XElement("DNgay", D(c.To)),
                new XElement("HThuc", c.Action switch { "add" => 1, "extend" => 2, _ => 3 })))));
        return new XDocument(new XDeclaration("1.0", "UTF-8", null),
            new XElement("TKhai",
                new XElement("DLTKhai", new XAttribute("Id", "TKhai"), tt, nd),
                new XElement("DSCKS", new XElement("NNT"))));
    }
}
