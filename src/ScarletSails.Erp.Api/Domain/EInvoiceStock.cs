using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>
/// Thông tin vận chuyển của phiếu xuất kho điện tử (khoản 7 Điều 8 NĐ 254/2026/NĐ-CP + nội dung phiếu xuất kho tại điểm g "hoá đơn không nhất thiết đủ nội dung" của NĐ 254; thẻ NBan / NMua mục d, e Phần II QĐ 1233/QĐ-CT).
/// </summary>
/// <param name="OrderRef">Lệnh điều động nội bộ (LDDNBo — bắt buộc với 03/XKNB).</param>
/// <param name="ContractNo">Hợp đồng kinh tế số (HDKTSo — bắt buộc với 04/HGĐL).</param>
/// <param name="ContractDate">Ngày hợp đồng kinh tế (HDKTNgay — bắt buộc với 04/HGĐL).</param>
/// <param name="TransportContract">Hợp đồng vận chuyển số (HDSo, không bắt buộc).</param>
/// <param name="Shipper">Họ tên người xuất hàng (HVTNXHang, không bắt buộc).</param>
/// <param name="Carrier">Tên người vận chuyển (TNVChuyen — bắt buộc với 04/HGĐL).</param>
/// <param name="Vehicle">Phương tiện vận chuyển (PTVChuyen — bắt buộc).</param>
/// <param name="FromAddress">Địa chỉ kho xuất hàng (NBan DChi — bắt buộc).</param>
/// <param name="ReceiverName">Tên người nhận hàng (NMua Ten).</param>
/// <param name="ReceiverTaxCode">Mã số thuế người nhận hàng (NMua MST, nếu có).</param>
/// <param name="ToAddress">Địa chỉ kho nhận hàng (NMua DChi — bắt buộc).</param>
/// <param name="ReceiverContact">Họ tên người nhận hàng (HVTNNHang, không bắt buộc).</param>
/// <param name="ShowPrice">03/XKNB: ghi đơn giá / thành tiền (giá vốn xuất kho) — không bắt buộc. 04/HGĐL luôn ghi.</param>
public sealed record EInvoiceTransport(string? OrderRef, string? ContractNo, DateTime? ContractDate, string? TransportContract, string? Shipper,
    string? Carrier, string? Vehicle, string? FromAddress, string? ReceiverName, string? ReceiverTaxCode, string? ToAddress, string? ReceiverContact,
    bool ShowPrice = true);

/// <summary>Một dòng hàng của phiếu xuất kho (TChat 1). Đơn giá / thành tiền = giá vốn xuất kho của phiếu chuyển kho.</summary>
public sealed record EInvoiceStockLine(int LineNo, string? Code, string Name, string? Unit, decimal Quantity, decimal UnitPrice, decimal Amount);

/// <summary>
/// Phiếu xuất kho điện tử — chứng từ được sử dụng và quản lý như hoá đơn (khoản 7 Điều 8 NĐ 254/2026/NĐ-CP), mẫu số 6 (Phụ lục I TT 91/2026/TT-BTC):
/// chữ thứ 4 của ký hiệu N = phiếu xuất kho kiêm vận chuyển nội bộ (03/XKNB), B = phiếu xuất kho hàng gửi bán đại lý (04/HGĐL).
/// Không thể hiện tiền thuế, thuế suất, tổng tiền thanh toán (điểm g, nội dung phiếu xuất kho — NĐ 254).
/// </summary>
public sealed record EInvoiceStockDoc(string TemplateCode, string Serial, int? InvoiceNo, DateTime IssueDate, string Currency, decimal ExchangeRate,
    EInvoiceParty Sender, EInvoiceTransport Transport, IReadOnlyList<EInvoiceStockLine> Lines, string? Note, EInvoiceRelation? Related = null)
{
    public bool IsAgency => EInvoiceStockRules.IsAgency(Serial);
    public decimal Total => Lines.Sum(l => l.Amount);
}

public static class EInvoiceStockRules
{
    public const string Template = "6";
    public const string InternalTitle = "Phiếu xuất kho kiêm vận chuyển nội bộ";
    public const string AgencyTitle = "Phiếu xuất kho hàng gửi bán đại lý";
    private static readonly Regex TaxCode = new(@"^\d{10}(-\d{3})?$|^\d{12}$", RegexOptions.Compiled);
    private static readonly Regex Serial = new(@"^[CK]\d{2}[NB][A-Z]{2}$", RegexOptions.Compiled);

    /// <summary>Ký hiệu chữ thứ 4 là B: phiếu xuất kho hàng gửi bán đại lý; N: kiêm vận chuyển nội bộ.</summary>
    public static bool IsAgency(string serial) => serial.Length >= 4 && serial[3] == 'B';
    public static bool IsStockSerial(string serial) => Serial.IsMatch(serial);
    public static string Title(string serial) => IsAgency(serial) ? AgencyTitle : InternalTitle;
    public static string FormCode(string serial) => IsAgency(serial) ? "04/HGĐL" : "03/XKNB";

    private static void Len(List<string> errs, string? v, int max, string label)
    {
        if (v is not null && v.Trim().Length > max) errs.Add($"{label} tối đa {max} ký tự (QĐ 1233/QĐ-CT).");
    }

    /// <summary>Lỗi của phiếu (rỗng = hợp lệ). Gom đủ lỗi để sửa một lần.</summary>
    public static List<string> Validate(EInvoiceStockDoc d)
    {
        var errs = new List<string>();
        var t = d.Transport;
        if (d.TemplateCode != Template) errs.Add("Phiếu xuất kho điện tử dùng ký hiệu mẫu số 6.");
        if (!Serial.IsMatch(d.Serial)) errs.Add($"Ký hiệu \"{d.Serial}\" không phải ký hiệu phiếu xuất kho (VD: K26NAA — kiêm vận chuyển nội bộ, K26BAA — gửi bán đại lý).");
        else if (d.Serial.Substring(1, 2) != (d.IssueDate.Year % 100).ToString("00")) errs.Add($"Ký hiệu {d.Serial} không khớp năm lập {d.IssueDate.Year}.");
        if (string.IsNullOrWhiteSpace(d.Sender.Name)) errs.Add("Thiếu tên người xuất hàng (Hệ thống › Đơn vị).");
        if (string.IsNullOrWhiteSpace(d.Sender.TaxCode) || !TaxCode.IsMatch(d.Sender.TaxCode.Trim())) errs.Add("Mã số thuế người xuất hàng chưa có hoặc không đúng dạng (Hệ thống › Đơn vị).");
        if (string.IsNullOrWhiteSpace(t.FromAddress)) errs.Add("Chưa có địa chỉ kho xuất hàng (khai địa chỉ ở danh mục kho hoặc nhập trên phiếu).");
        Len(errs, t.FromAddress, 400, "Địa chỉ kho xuất hàng");
        if (string.IsNullOrWhiteSpace(t.ToAddress)) errs.Add("Chưa có địa chỉ kho nhận hàng (khai địa chỉ ở danh mục kho hoặc nhập trên phiếu).");
        Len(errs, t.ToAddress, 400, "Địa chỉ kho nhận hàng");
        if (string.IsNullOrWhiteSpace(t.Vehicle)) errs.Add("Chưa nhập phương tiện vận chuyển.");
        Len(errs, t.Vehicle, 50, "Phương tiện vận chuyển");
        Len(errs, t.Shipper, 100, "Họ tên người xuất hàng");
        Len(errs, t.Carrier, 100, "Tên người vận chuyển");
        Len(errs, t.ReceiverName, 400, "Tên người nhận hàng");
        Len(errs, t.ReceiverContact, 100, "Họ tên người nhận hàng");
        if (!string.IsNullOrWhiteSpace(t.ReceiverTaxCode) && !TaxCode.IsMatch(t.ReceiverTaxCode.Trim()))
            errs.Add($"Mã số thuế người nhận hàng \"{t.ReceiverTaxCode}\" không đúng dạng.");
        if (d.IsAgency)
        {
            if (string.IsNullOrWhiteSpace(t.ContractNo)) errs.Add("Phiếu gửi bán đại lý: nhập số hợp đồng kinh tế với đại lý.");
            Len(errs, t.ContractNo, 255, "Số hợp đồng kinh tế");
            if (t.ContractDate is not DateTime cd) errs.Add("Phiếu gửi bán đại lý: nhập ngày hợp đồng kinh tế.");
            else if (cd.Date > d.IssueDate.Date) errs.Add("Ngày hợp đồng kinh tế sau ngày lập phiếu.");
            if (string.IsNullOrWhiteSpace(t.Carrier)) errs.Add("Phiếu gửi bán đại lý: nhập tên người vận chuyển.");
            if (string.IsNullOrWhiteSpace(t.ReceiverName)) errs.Add("Phiếu gửi bán đại lý: nhập tên đại lý nhận hàng.");
            if (string.IsNullOrWhiteSpace(t.ReceiverTaxCode)) errs.Add("Phiếu gửi bán đại lý: nhập mã số thuế đại lý nhận hàng.");
            Len(errs, t.TransportContract, 50, "Số hợp đồng vận chuyển");
        }
        else
        {
            if (string.IsNullOrWhiteSpace(t.OrderRef)) errs.Add("Phiếu kiêm vận chuyển nội bộ: nhập lệnh điều động nội bộ.");
            Len(errs, t.OrderRef, 255, "Lệnh điều động nội bộ");
            Len(errs, t.TransportContract, 255, "Số hợp đồng vận chuyển");
        }
        if (d.Lines.Count == 0) errs.Add("Phiếu không có dòng hàng.");
        foreach (var l in d.Lines)
        {
            if (string.IsNullOrWhiteSpace(l.Name)) errs.Add($"Dòng {l.LineNo}: thiếu tên hàng hoá.");
            if (l.Quantity <= 0) errs.Add($"Dòng {l.LineNo}: số lượng phải lớn hơn 0.");
        }
        if (d.Related is { } r)
        {
            if (r.Kind != "replace") errs.Add("Phiếu xuất kho lập sai: lập phiếu thay thế (điều chỉnh chưa hỗ trợ).");
            else if (EInvoiceAdjustReasons.Error("replace", r.ReasonCode, r.Serial) is { } re) errs.Add(re);
            if (d.IssueDate.Date < r.IssueDate.Date) errs.Add($"Ngày lập phải từ ngày phiếu bị thay thế ({r.IssueDate.ToString("dd'/'MM'/'yyyy", CultureInfo.InvariantCulture)}).");
        }
        return errs;
    }

    /// <summary>
    /// XML theo QĐ 1233/QĐ-CT Phần II mục d (03/XKNB) / e (04/HGĐL), định dạng 2.1.1: TTChung (PBan, THDon, KHMSHDon, KHHDon, SHDon, NLap, DVTTe, TGia, MSTTCGP,
    /// TTHDLQuan), NDHDon (NBan, NMua, DSHHDVu — không có TToan). Chữ ký số (DSCKS) / mã CQT (MCCQT) do nhà cung cấp / cơ quan thuế điền.
    /// </summary>
    public static XDocument BuildXml(EInvoiceStockDoc d)
    {
        var md = d.Currency == "VND" ? 0 : 2;
        static string N(decimal v, int dec = 0) => decimal.Round(v, dec, MidpointRounding.AwayFromZero).ToString(dec == 0 ? "0" : "0.###", CultureInfo.InvariantCulture);
        static XElement? Opt(string name, string? v) => string.IsNullOrWhiteSpace(v) ? null : new XElement(name, v.Trim());
        static string Day(DateTime x) => x.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var t = d.Transport;
        var price = d.IsAgency || t.ShowPrice;

        XElement seller = d.IsAgency
            ? new XElement("NBan",
                new XElement("Ten", d.Sender.Name.Trim()),
                new XElement("MST", d.Sender.TaxCode?.Trim()),
                new XElement("HDKTSo", t.ContractNo?.Trim()),
                new XElement("HDKTNgay", t.ContractDate is DateTime cd ? Day(cd) : null),
                new XElement("DChi", t.FromAddress?.Trim()),
                Opt("HVTNXHang", t.Shipper),
                new XElement("TNVChuyen", t.Carrier?.Trim()),
                Opt("HDSo", t.TransportContract),
                new XElement("PTVChuyen", t.Vehicle?.Trim()))
            : new XElement("NBan",
                new XElement("Ten", d.Sender.Name.Trim()),
                new XElement("MST", d.Sender.TaxCode?.Trim()),
                new XElement("LDDNBo", t.OrderRef?.Trim()),
                new XElement("DChi", t.FromAddress?.Trim()),
                Opt("HDSo", t.TransportContract),
                Opt("HVTNXHang", t.Shipper),
                Opt("TNVChuyen", t.Carrier),
                new XElement("PTVChuyen", t.Vehicle?.Trim()));
        // NMua: XKNB — Ten, MST, DChi, HVTNNHang; HGĐL — Ten, MST, HVTNNHang, DChi (thứ tự theo bảng của từng mẫu).
        XElement buyer = d.IsAgency
            ? new XElement("NMua",
                new XElement("Ten", t.ReceiverName?.Trim()),
                new XElement("MST", t.ReceiverTaxCode?.Trim()),
                Opt("HVTNNHang", t.ReceiverContact),
                new XElement("DChi", t.ToAddress?.Trim()))
            : new XElement("NMua",
                Opt("Ten", t.ReceiverName),
                Opt("MST", t.ReceiverTaxCode),
                new XElement("DChi", t.ToAddress?.Trim()),
                Opt("HVTNNHang", t.ReceiverContact));

        var items = d.Lines.Select((l, i) => new XElement("HHDVu",
            new XElement("TChat", 1),
            new XElement("STT", i + 1),
            Opt("MHHDVu", l.Code),
            new XElement("THHDVu", l.Name.Trim()),
            Opt("DVTinh", l.Unit),
            new XElement("SLuong", N(l.Quantity, 3)),
            price ? new XElement("DGia", N(l.UnitPrice, 2)) : null,
            price ? new XElement("ThTien", N(l.Amount, md)) : null));

        var dlhdon = new XElement("DLHDon", new XAttribute("Id", "data"),
            new XElement("TTChung",
                new XElement("PBan", EInvoiceRules.FormatVersion),
                new XElement("THDon", Title(d.Serial)),
                new XElement("KHMSHDon", d.TemplateCode),
                new XElement("KHHDon", d.Serial),
                new XElement("SHDon", d.InvoiceNo?.ToString(CultureInfo.InvariantCulture) ?? ""),
                new XElement("NLap", Day(d.IssueDate)),
                new XElement("DVTTe", d.Currency),
                d.Currency == "VND" ? null : new XElement("TGia", N(d.ExchangeRate, 2)),
                new XElement("MSTTCGP", ""),
                d.Related is { } rel
                    ? new XElement("TTHDLQuan",
                        new XElement("TCHDon", 1),
                        new XElement("LHDCLQuan", rel.LegalType),
                        new XElement("KHMSHDCLQuan", rel.TemplateCode),
                        new XElement("KHHDCLQuan", rel.Serial),
                        new XElement("SHDCLQuan", rel.InvoiceNo.ToString("00000000", CultureInfo.InvariantCulture)),
                        new XElement("NLHDCLQuan", Day(rel.IssueDate)),
                        new XElement("LDDCTThe", rel.ReasonCode),
                        Opt("GChu", rel.Note))
                    : null),
            new XElement("NDHDon", seller, buyer, new XElement("DSHHDVu", items)),
            Opt("GChu", d.Note));
        return new XDocument(new XDeclaration("1.0", "UTF-8", null),
            new XElement("HDon", dlhdon, new XElement("MCCQT"), new XElement("DSCKS", new XElement("NBan"), new XElement("CCKSKhac"))));
    }
}
