using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

public sealed record VatTaxpayer(string TaxCode, string Name, string? Address);

/// <summary>Cơ quan thuế nơi nộp, đại lý thuế (nếu có), người ký tờ khai.</summary>
public sealed record TaxOfficeInfo(string? OfficeCode, string? OfficeName, string? AgentTaxCode, string? AgentName, string? AgentContract, string? Signer);

/// <summary>
/// Tệp XML tờ khai thuế GTGT khấu trừ (mẫu 01/GTGT) để nhập vào phần mềm hỗ trợ kê khai của cơ quan thuế.
/// Bố cục theo cấu trúc hồ sơ khai thuế điện tử (thông tin chung + chỉ tiêu tờ khai chính ctNN).
/// CHƯA đối chiếu với lược đồ XSD chính thức: phải thử nhập vào phần mềm kê khai trước khi dùng thật;
/// mã/phiên bản tờ khai đặt ở hằng số để sửa một chỗ khi lược đồ đổi.
/// </summary>
public static class VatReturnXml
{
    public const string Namespace = "http://kekhaithue.gdt.gov.vn/TKhaiThue";
    public const string FormCode = "842";
    public const string FormName = "TỜ KHAI THUẾ GIÁ TRỊ GIA TĂNG (Mẫu số 01/GTGT)";
    public const string SchemaVersion = "2.6.0";

    /// <summary>Chỉ tiêu xuất ra tệp theo thứ tự trên tờ khai.</summary>
    public static readonly string[] Indicators =
        ["22", "23", "24", "23a", "24a", "25", "26", "27", "28", "29", "30", "31", "32", "33", "34", "35", "36", "37", "38", "39a", "40a", "40b", "40", "41", "42", "43"];

    /// <summary>Chỉ tiêu chỉ ghi vào tệp khi có số (244): [32a], và [32b], [34a] của mẫu áp dụng từ kỳ tháng 7/2026 — chưa đối chiếu lược đồ mới.</summary>
    private static readonly Dictionary<string, string[]> OptionalAfter = new() { ["33"] = ["32a", "32b"], ["34"] = ["34a"] };

    /// <summary>Kỳ khai: tháng (M, "MM/yyyy") hoặc quý (Q, "q/yyyy"); khoảng ngày khác bị từ chối.</summary>
    public static (string Kind, string Period) PeriodOf(DateTime from, DateTime to)
    {
        from = from.Date;
        to = to.Date;
        if (from.Day == 1 && to == from.AddMonths(1).AddDays(-1)) return ("M", from.ToString("MM/yyyy", CultureInfo.InvariantCulture));
        if (from.Day == 1 && (from.Month - 1) % 3 == 0 && to == from.AddMonths(3).AddDays(-1)) return ("Q", $"{(from.Month - 1) / 3 + 1}/{from.Year}");
        throw new ErpException("Tệp XML tờ khai chỉ lập cho đúng một tháng hoặc một quý (từ ngày 01 đến ngày cuối kỳ).");
    }

    /// <param name="version">0 = tờ khai lần đầu (loaiTKhai C); n = bổ sung lần n (loaiTKhai B, soLan n).</param>
    public static string Build(VatTaxpayer payer, DateTime from, DateTime to, IReadOnlyDictionary<string, decimal> values, DateTime now,
        int version = 0, TaxOfficeInfo? office = null)
    {
        if (string.IsNullOrWhiteSpace(payer.TaxCode)) throw new ErpException("Đơn vị chưa có mã số thuế — khai ở Thông tin đơn vị trước khi xuất tờ khai.");
        var (kind, period) = PeriodOf(from, to);
        XNamespace ns = Namespace;
        string D(DateTime d) => d.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        string N(string key) => decimal.Round(values.GetValueOrDefault(key), 0, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture);

        var main = new XElement(ns + "CTieuTKhaiChinh",
            new XElement(ns + "ct21", "0"),
            Indicators.SelectMany(k => new[] { k }.Concat(OptionalAfter.GetValueOrDefault(k, []).Where(o => values.GetValueOrDefault(o) != 0)))
                .Select(k => new XElement(ns + ("ct" + k), N(k))));
        var doc = new XDocument(new XDeclaration("1.0", "UTF-8", null),
            new XElement(ns + "HSoThueDTu",
                new XElement(ns + "HSoKhaiThue",
                    new XElement(ns + "TTinChung",
                        new XElement(ns + "TTinDVu",
                            new XElement(ns + "maDVu", "ERP"),
                            new XElement(ns + "tenDVu", "Scarlet Sails ERP"),
                            new XElement(ns + "pbanDVu", "1.0")),
                        new XElement(ns + "TTinTKhaiThue",
                            new XElement(ns + "TKhaiThue",
                                new XElement(ns + "maTKhai", FormCode),
                                new XElement(ns + "tenTKhai", FormName),
                                new XElement(ns + "pbanTKhaiXML", SchemaVersion),
                                new XElement(ns + "loaiTKhai", version == 0 ? "C" : "B"),
                                new XElement(ns + "soLan", version.ToString(CultureInfo.InvariantCulture)),
                                new XElement(ns + "KyKKhaiThue",
                                    new XElement(ns + "kieuKy", kind),
                                    new XElement(ns + "kyKKhai", period),
                                    new XElement(ns + "kyKKhaiTuNgay", D(from)),
                                    new XElement(ns + "kyKKhaiDenNgay", D(to))),
                                new XElement(ns + "maCQTNoiNop", office?.OfficeCode ?? ""),
                                new XElement(ns + "tenCQTNoiNop", office?.OfficeName ?? ""),
                                new XElement(ns + "ngayLapTKhai", now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
                                new XElement(ns + "nguoiKy", office?.Signer ?? ""),
                                new XElement(ns + "ngayKy", now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))),
                            new XElement(ns + "NNT",
                                new XElement(ns + "mst", payer.TaxCode.Trim()),
                                new XElement(ns + "tenNNT", payer.Name),
                                new XElement(ns + "dchiNNT", payer.Address ?? "")),
                            string.IsNullOrWhiteSpace(office?.AgentTaxCode) ? null : new XElement(ns + "DLyThue",
                                new XElement(ns + "mstDLyThue", office!.AgentTaxCode!.Trim()),
                                new XElement(ns + "tenDLyThue", office.AgentName ?? ""),
                                new XElement(ns + "soHDongDLyThue", office.AgentContract ?? "")))),
                    main)));

        var sb = new StringBuilder();
        using (var w = XmlWriter.Create(new Utf8StringWriter(sb), new XmlWriterSettings { Indent = true, Encoding = new UTF8Encoding(false) }))
            doc.Save(w);
        return sb.ToString();
    }

    private sealed class Utf8StringWriter(StringBuilder sb) : StringWriter(sb, CultureInfo.InvariantCulture)
    {
        public override Encoding Encoding => new UTF8Encoding(false);
    }
}
