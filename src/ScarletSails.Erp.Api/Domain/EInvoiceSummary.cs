using System.Globalization;
using System.Xml.Linq;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Một dòng bảng tổng hợp (một dòng hàng của một hoá đơn) — cột (1)…(20) mẫu 01/TH-HĐĐT, thẻ DLieu QĐ 1233/QĐ-CT.</summary>
/// <param name="Status">TThai (Phụ lục IX QĐ 1233): 0 mới, 2 điều chỉnh, 3 thay thế, 4 giải trình, 5 sai sót do tổng hợp.</param>
/// <param name="VatRate">TSuat đúng như trên XML hoá đơn (Phụ lục V: 10%, 8%, 0%, KCT, KKKNT, KHAC:…).</param>
public sealed record SummaryRow(int No, int Status, string TemplateCode, string Serial, int InvoiceNo, DateTime IssueDate, string? BuyerName, string? BuyerTaxCode,
    string? BuyerAddress, string? CustomerCode, string? ItemCode, string ItemName, string? Unit, decimal? Quantity, decimal Net, string? VatRate, decimal Vat,
    decimal Total, decimal? ExchangeRate, int? RelLegalType = null, string? RelTemplate = null, string? RelSerial = null, int? RelInvoiceNo = null,
    int? ReasonCode = null, string? Note = null);

/// <summary>Bảng tổng hợp dữ liệu hoá đơn điện tử (01/TH-HĐĐT). <paramref name="ListNo"/> / <paramref name="ListDate"/>: hoá đơn thay thế / điều chỉnh theo bảng kê 01/BK-ĐCTT.</summary>
public sealed record SummaryDoc(string PeriodType, int Year, int PeriodNo, bool First, int? SupplementNo, int SeqNo, string Currency, int GoodsType, DateTime Date,
    string? Place, string CompanyName, string? TaxCode, string? Address, string? ListNo, DateTime? ListDate, IReadOnlyList<SummaryRow> Rows);

/// <summary>Thông tin hoá đơn liên quan (hoá đơn bị thay thế / điều chỉnh) để ghi cột (18).</summary>
public sealed record SummaryRelated(string TemplateCode, string Serial, int InvoiceNo, DateTime IssueDate, int ReasonCode);

/// <summary>
/// Bảng tổng hợp dữ liệu hoá đơn điện tử gửi cơ quan thuế — điểm a.1 khoản 3 Điều 16 NĐ 254/2026/NĐ-CP (hoá đơn không mã của dịch vụ bưu chính, viễn thông, bảo hiểm,
/// tài chính ngân hàng, vận tải hàng không, chứng khoán, tài sản mã hoá, sàn các-bon; điện, nước có mã khách hàng / MST; tổ chức nước ngoài qua nền tảng số):
/// lập theo tháng hoặc quý, gửi chậm nhất cùng hạn tờ khai thuế GTGT. Mẫu 01/TH-HĐĐT Phụ lục III TT 91/2026/TT-BTC (điểm b khoản 6 Điều 4; điểm đ, e khoản 1
/// Điều 10: hoá đơn đã gửi theo bảng tổng hợp mà lập sai → điều chỉnh / thay thế trên bảng tổng hợp kỳ sau, không gửi 04/SS; thiếu / sai → bảng bổ sung).
/// XML: thẻ BTHDLieu, QĐ 1233/QĐ-CT Phần II mục IV.1 (2.1.1); loại kỳ / kỳ — Phụ lục VII, trạng thái — Phụ lục IX.
/// </summary>
public static class SummaryRules
{
    public const string FormCode = "01/TH-HĐĐT";
    public const string FormName = "Bảng tổng hợp dữ liệu hóa đơn điện tử gửi cơ quan thuế";

    public static readonly IReadOnlyDictionary<int, string> StatusLabels = new Dictionary<int, string>
    {
        [0] = "Mới", [2] = "Điều chỉnh", [3] = "Thay thế", [4] = "Giải trình", [5] = "Sai sót do tổng hợp",
    };

    /// <summary>Thẻ KDLieu (Phụ lục VII): tháng "MM/YYYY", quý "Q/YYYY".</summary>
    public static string PeriodText(string type, int year, int no) => type == "T" ? $"{no:00}/{year}" : $"{no}/{year}";
    public static string PeriodLabel(string type, int year, int no) => type == "T" ? $"Tháng {no:00}/{year}" : $"Quý {no}/{year}";

    public static (DateTime From, DateTime To) Range(string type, int year, int no)
    {
        var from = type == "T" ? new DateTime(year, no, 1) : new DateTime(year, (no - 1) * 3 + 1, 1);
        return (from, from.AddMonths(type == "T" ? 1 : 3).AddDays(-1));
    }

    /// <summary>Hạn gửi = hạn nộp tờ khai thuế GTGT của kỳ (tháng: ngày 20 tháng sau; quý: ngày cuối tháng đầu quý sau), gặp nghỉ lùi sang ngày làm việc kế tiếp.</summary>
    public static DateTime Due(string type, int year, int no, IReadOnlyCollection<DateTime>? holidays = null)
    {
        var (_, to) = Range(type, year, no);
        var next = to.AddDays(1);
        var d = type == "T" ? new DateTime(next.Year, next.Month, 20) : new DateTime(next.Year, next.Month, DateTime.DaysInMonth(next.Year, next.Month));
        var off = (holidays ?? []).Select(x => x.Date).ToHashSet();
        while (d.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday || off.Contains(d)) d = d.AddDays(1);
        return d;
    }

    /// <summary>TThai theo loại hoá đơn: gốc 0 (mới), điều chỉnh 2, thay thế 3.</summary>
    public static int StatusOf(string kind) => kind switch { "replace" => 3, "adjust" => 2, _ => 0 };

    private static string? Val(XElement? parent, string name) => parent?.Element(name)?.Value is { Length: > 0 } v ? v.Trim() : null;

    /// <summary>Đơn vị tiền tệ trên XML hoá đơn.</summary>
    public static string CurrencyOf(string xml) => XDocument.Parse(xml).Descendants("DVTTe").FirstOrDefault()?.Value.Trim() is { Length: > 0 } c ? c : "VND";

    /// <summary>
    /// Các dòng của một hoá đơn trên bảng tổng hợp: mỗi dòng hàng trên XML hoá đơn đã lập một dòng (mặt hàng, số lượng, thuế suất), thuế từng dòng như
    /// <see cref="ErrorListRules.ParseXmlLines"/> (khớp tổng thuế theo thuế suất); dòng chiết khấu thương mại mang dấu trừ như trên hoá đơn. Người mua lấy từ thẻ NMua.
    /// </summary>
    /// <param name="rel">Hoá đơn bị thay thế / điều chỉnh (một hoá đơn); null với hoá đơn gốc hoặc hoá đơn theo bảng kê.</param>
    public static List<SummaryRow> FromInvoice(string xml, int startNo, int status, string templateCode, string serial, int invoiceNo, DateTime issueDate,
        string? customerCode, SummaryRelated? rel)
    {
        var x = XDocument.Parse(xml);
        var buyer = x.Descendants("NMua").FirstOrDefault();
        var cur = CurrencyOf(xml);
        decimal? rate = cur == "VND" ? null : decimal.Parse(x.Descendants("TGia").FirstOrDefault()?.Value ?? "1", CultureInfo.InvariantCulture);
        var rates = x.Descendants("HHDVu").Where(h => Val(h, "TChat") != "4").Select(h => Val(h, "TSuat")).ToList();
        var lines = ErrorListRules.ParseXmlLines(xml);
        return lines.Select((l, i) => new SummaryRow(startNo + i, status, templateCode, serial, invoiceNo, issueDate.Date, Val(buyer, "Ten"), Val(buyer, "MST"),
            Val(buyer, "DChi"), string.IsNullOrWhiteSpace(customerCode) ? null : customerCode.Trim(), l.Code, l.Name, l.Unit, l.Quantity == 0 ? null : l.Quantity,
            l.Net, i < rates.Count ? rates[i] : null, l.Vat, l.Net + l.Vat, rate,
            rel is null ? null : EInvoiceRules.LegalType(rel.IssueDate), rel?.TemplateCode, rel?.Serial, rel?.InvoiceNo, rel?.ReasonCode)).ToList();
    }

    /// <summary>Cột (18) "Thông tin hóa đơn liên quan".</summary>
    public static string RelatedText(SummaryDoc d, SummaryRow r)
        => r.RelSerial is not null ? $"Ký hiệu mẫu số {r.RelTemplate}, ký hiệu {r.RelSerial}, số {r.RelInvoiceNo:00000000}"
            : d.ListNo is not null && r.Status is 2 or 3 ? $"Bảng kê 01/BK-ĐCTT số {d.ListNo} ngày {d.ListDate:dd'/'MM'/'yyyy}" : "";

    public static List<string> Validate(SummaryDoc d)
    {
        var errs = new List<string>();
        if (string.IsNullOrWhiteSpace(d.Place)) errs.Add("Nhập địa danh.");
        else if (d.Place.Trim().Length > 50) errs.Add("Địa danh tối đa 50 ký tự (QĐ 1233/QĐ-CT).");
        if (string.IsNullOrWhiteSpace(d.TaxCode)) errs.Add("Đơn vị chưa có mã số thuế (Hệ thống › Đơn vị).");
        if (d.Rows.Count == 0) errs.Add("Bảng tổng hợp không có hoá đơn.");
        var (from, to) = Range(d.PeriodType, d.Year, d.PeriodNo);
        if (d.Date.Date < from) errs.Add("Ngày lập bảng phải từ ngày đầu kỳ dữ liệu.");
        if (d.Rows.Any(r => r.IssueDate < from || r.IssueDate > to)) errs.Add($"Có hoá đơn ngoài kỳ dữ liệu {PeriodLabel(d.PeriodType, d.Year, d.PeriodNo)}.");
        if (!d.First && d.SupplementNo is null) errs.Add("Bảng bổ sung phải có lần bổ sung.");
        if (d.ListNo is not null && d.Rows.Select(r => (r.TemplateCode, r.Serial, r.InvoiceNo)).Distinct().Count() != 1)
            errs.Add("Bảng tổng hợp kèm bảng kê 01/BK-ĐCTT chỉ gồm một hoá đơn thay thế / điều chỉnh (QĐ 1233/QĐ-CT Phần II mục IV.5).");
        foreach (var r in d.Rows.Where(r => r.Status is 2 or 3 && d.ListNo is null && r.RelSerial is null))
            errs.Add($"Hoá đơn {r.Serial}/{r.InvoiceNo}: thiếu thông tin hoá đơn bị {(r.Status == 3 ? "thay thế" : "điều chỉnh")}.");
        if (d.Currency != "VND" && d.Rows.Any(r => r.ExchangeRate is null or <= 0)) errs.Add("Hoá đơn ngoại tệ phải có tỷ giá.");
        return errs;
    }

    public static XDocument BuildXml(SummaryDoc d)
    {
        var md = d.Currency == "VND" ? 0 : 2;
        static string N(decimal v, int dec) => decimal.Round(v, dec, MidpointRounding.AwayFromZero).ToString(dec == 0 ? "0" : "0.######", CultureInfo.InvariantCulture);
        static XElement? Opt(string name, string? v) => string.IsNullOrWhiteSpace(v) ? null : new XElement(name, v.Trim());
        static string Day(DateTime x) => x.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        var rows = d.Rows.Select(r => new XElement("DLieu",
            new XElement("STT", r.No),
            new XElement("KHMSHDon", r.TemplateCode),
            new XElement("KHHDon", r.Serial),
            new XElement("SHDon", r.InvoiceNo.ToString(CultureInfo.InvariantCulture)),
            new XElement("NLap", Day(r.IssueDate)),
            Opt("TNMua", r.BuyerName),
            Opt("MSTNMua", r.BuyerTaxCode),
            Opt("DChi", r.BuyerAddress),
            Opt("MKHang", r.CustomerCode),
            Opt("MHHDVu", r.ItemCode),
            new XElement("THHDVu", r.ItemName.Trim()),
            Opt("DVTinh", r.Unit),
            r.Quantity is decimal q ? new XElement("SLuong", N(q, 6)) : null,
            new XElement("TTCThue", N(r.Net, md)),
            Opt("TSuat", r.VatRate),
            new XElement("TgTThue", N(r.Vat, md)),
            new XElement("TgTTToan", N(r.Total, md)),
            d.Currency == "VND" ? null : new XElement("TGia", N(r.ExchangeRate ?? 0, 2)),
            new XElement("TThai", r.Status),
            r.RelSerial is null ? null : new XElement("LHDCLQuan", r.RelLegalType),
            r.RelSerial is null ? null : new XElement("KHMSHDCLQuan", r.RelTemplate),
            r.RelSerial is null ? null : new XElement("KHHDCLQuan", r.RelSerial),
            r.RelSerial is null ? null : new XElement("SHDCLQuan", r.RelInvoiceNo?.ToString("00000000", CultureInfo.InvariantCulture)),
            r.RelSerial is null || r.ReasonCode is null ? null : new XElement("LDDCTThe", r.ReasonCode),
            Opt("GChu", r.Note)));

        var data = new XElement("DLBTHop", new XAttribute("Id", "data"),
            new XElement("TTChung",
                new XElement("PBan", EInvoiceRules.FormatVersion),
                new XElement("MSo", FormCode),
                new XElement("Ten", FormName),
                new XElement("SBTHDLieu", d.SeqNo),
                new XElement("DDanh", d.Place?.Trim()),
                new XElement("LKDLieu", d.PeriodType),
                new XElement("KDLieu", PeriodText(d.PeriodType, d.Year, d.PeriodNo)),
                new XElement("LDau", d.First ? 1 : 0),
                d.First ? null : new XElement("BSLThu", d.SupplementNo),
                new XElement("NLap", Day(d.Date)),
                new XElement("TNNT", d.CompanyName.Trim()),
                new XElement("MST", d.TaxCode?.Trim()),
                Opt("DChi", d.Address),
                new XElement("DVTTe", d.Currency),
                new XElement("HDDIn", 0),
                new XElement("LHHoa", d.GoodsType),
                d.ListNo is null ? null : new XElement("SBKCLQuan", d.ListNo.Trim()),
                d.ListDate is DateTime ld ? new XElement("NBKCLQuan", Day(ld)) : null),
            new XElement("NDBTHDLieu", new XElement("DSDLieu", rows)));
        return new XDocument(new XDeclaration("1.0", "UTF-8", null),
            new XElement("BTHDLieu", data, new XElement("DSCKS", new XElement("NNT"), new XElement("CCKSKhac"))));
    }
}
