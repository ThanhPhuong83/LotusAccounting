using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Một dòng tờ khai 01/TTĐB: hàng hoá / dịch vụ chịu thuế TTĐB bán ra trong kỳ (hàng bị trả lại đã trừ).</summary>
public sealed record ExciseReturnRow(string Name, string Unit, decimal Quantity, decimal Sales, decimal Taxable, decimal? Rate, decimal Deductible, decimal Payable);

/// <summary>Một dòng phụ lục 01-1/TTĐB: nguyên liệu chịu TTĐB — số mua / thuế đã nộp trong kỳ, số dùng cho hàng bán, thuế được khấu trừ.</summary>
public sealed record ExciseMaterialRow(string Name, string Unit, string Products, decimal PaidQty, decimal PaidExcise, decimal UsedQty, decimal Deductible);

/// <summary>Một dòng tờ khai 01/TAIN: loại tài nguyên khai thác, sản lượng chịu thuế × giá tính thuế đơn vị × thuế suất.</summary>
public sealed record ResourceReturnRow(string Resource, string Unit, decimal Quantity, decimal Price, decimal Rate, decimal Tax);

/// <summary>
/// Tệp XML tờ khai thuế TTĐB (01/TTĐB + phụ lục 01-1/TTĐB) và thuế tài nguyên (01/TAIN) theo cấu trúc hồ sơ khai thuế điện tử (thông tin chung như
/// <see cref="VatReturnXml"/> + chỉ tiêu tờ khai chính dạng bảng). CHƯA đối chiếu với lược đồ XSD chính thức, mã tờ khai / phiên bản / tên thẻ dòng bảng
/// đặt ở hằng số để sửa một chỗ khi có lược đồ: phải thử nhập vào phần mềm hỗ trợ kê khai trước khi dùng thật. Chỉ lập cho đúng một tháng.
/// </summary>
public static class TaxDeclarationXml
{
    /// <summary>Mã tờ khai trong hồ sơ — CẦN ĐỐI CHIẾU danh mục tờ khai của phần mềm kê khai (tạm ghi ký hiệu mẫu).</summary>
    public const string ExciseFormCode = "01/TTĐB";
    public const string ExciseFormName = "TỜ KHAI THUẾ TIÊU THỤ ĐẶC BIỆT (Mẫu số 01/TTĐB)";
    public const string ExciseAppendixName = "BẢNG XÁC ĐỊNH SỐ THUẾ TIÊU THỤ ĐẶC BIỆT ĐƯỢC KHẤU TRỪ (Mẫu số 01-1/TTĐB)";
    public const string ResourceFormCode = "01/TAIN";
    public const string ResourceFormName = "TỜ KHAI THUẾ TÀI NGUYÊN (Mẫu số 01/TAIN)";
    public const string SchemaVersion = "1.0.0";

    private static string N(decimal v, int decimals = 0)
        => decimal.Round(v, decimals, MidpointRounding.AwayFromZero).ToString(decimals == 0 ? "0" : "0." + new string('#', decimals), CultureInfo.InvariantCulture);

    /// <summary>Kỳ khai tháng "MM/yyyy" — khoảng ngày khác bị từ chối.</summary>
    public static string MonthOf(DateTime from, DateTime to)
    {
        if (from.Day == 1 && to.Date == from.Date.AddMonths(1).AddDays(-1)) return from.ToString("MM/yyyy", CultureInfo.InvariantCulture);
        throw new ErpException("Tệp XML tờ khai chỉ lập cho đúng một tháng (từ ngày 01 đến ngày cuối tháng).");
    }

    public static string Excise(VatTaxpayer payer, DateTime from, DateTime to, IReadOnlyList<ExciseReturnRow> rows, IReadOnlyList<ExciseMaterialRow> materials,
        DateTime now)
    {
        XNamespace ns = VatReturnXml.Namespace;
        var main = new XElement(ns + "CTieuTKhaiChinh",
            new XElement(ns + "HHDVu", rows.Select((r, k) => new XElement(ns + "ChiTietHHDVu", new XAttribute("id", $"ID_{k + 1}"),
                new XElement(ns + "ct1", k + 1),
                new XElement(ns + "ct2", r.Name),
                new XElement(ns + "ct3", r.Unit),
                new XElement(ns + "ct4", N(r.Quantity, 3)),
                new XElement(ns + "ct5", N(r.Sales)),
                new XElement(ns + "ct6", N(r.Taxable)),
                new XElement(ns + "ct7", N(r.Rate ?? 0, 2)),
                new XElement(ns + "ct8", N(r.Deductible)),
                new XElement(ns + "ct9", N(r.Payable))))),
            new XElement(ns + "tongCong",
                new XElement(ns + "ct5", N(rows.Sum(r => r.Sales))),
                new XElement(ns + "ct6", N(rows.Sum(r => r.Taxable))),
                new XElement(ns + "ct8", N(rows.Sum(r => r.Deductible))),
                new XElement(ns + "ct9", N(rows.Sum(r => r.Payable)))));
        var appendix = materials.Count == 0 ? null : new XElement(ns + "PLuc",
            new XElement(ns + "PL01_1_TTDB",
                new XElement(ns + "tenPLuc", ExciseAppendixName),
                materials.Select((m, k) => new XElement(ns + "ChiTietNLieu", new XAttribute("id", $"ID_{k + 1}"),
                    new XElement(ns + "ct1", k + 1),
                    new XElement(ns + "ct2", m.Name),
                    new XElement(ns + "ct3", m.Unit),
                    new XElement(ns + "ct4", m.Products),
                    new XElement(ns + "ct5", N(m.PaidQty, 3)),
                    new XElement(ns + "ct6", N(m.PaidExcise)),
                    new XElement(ns + "ct7", N(m.UsedQty, 3)),
                    new XElement(ns + "ct8", N(m.Deductible)))),
                new XElement(ns + "tongCong", new XElement(ns + "ct8", N(materials.Sum(m => m.Deductible))))));
        return Envelope(payer, ExciseFormCode, ExciseFormName, from, to, now, main, appendix);
    }

    public static string Resource(VatTaxpayer payer, DateTime from, DateTime to, IReadOnlyList<ResourceReturnRow> rows, DateTime now)
    {
        XNamespace ns = VatReturnXml.Namespace;
        var main = new XElement(ns + "CTieuTKhaiChinh",
            new XElement(ns + "TaiNguyen", rows.Select((r, k) => new XElement(ns + "ChiTietTaiNguyen", new XAttribute("id", $"ID_{k + 1}"),
                new XElement(ns + "ct1", k + 1),
                new XElement(ns + "ct2", r.Resource),
                new XElement(ns + "ct3", r.Unit),
                new XElement(ns + "ct4", N(r.Quantity, 3)),
                new XElement(ns + "ct5", N(r.Price, 2)),
                new XElement(ns + "ct6", N(r.Rate, 2)),
                new XElement(ns + "ct7", N(r.Tax))))),
            new XElement(ns + "tongCong", new XElement(ns + "ct7", N(rows.Sum(r => r.Tax)))));
        return Envelope(payer, ResourceFormCode, ResourceFormName, from, to, now, main, null);
    }

    /// <summary>Hồ sơ: thông tin chung (dịch vụ lập, tờ khai, kỳ tháng, người nộp thuế) + chỉ tiêu tờ khai chính (+ phụ lục).</summary>
    private static string Envelope(VatTaxpayer payer, string formCode, string formName, DateTime from, DateTime to, DateTime now, XElement main, XElement? appendix)
    {
        if (string.IsNullOrWhiteSpace(payer.TaxCode)) throw new ErpException("Đơn vị chưa có mã số thuế — khai ở Thông tin đơn vị trước khi xuất tờ khai.");
        var period = MonthOf(from, to);
        XNamespace ns = VatReturnXml.Namespace;
        string D(DateTime d) => d.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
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
                                new XElement(ns + "maTKhai", formCode),
                                new XElement(ns + "tenTKhai", formName),
                                new XElement(ns + "pbanTKhaiXML", SchemaVersion),
                                new XElement(ns + "loaiTKhai", "C"),
                                new XElement(ns + "soLan", "0"),
                                new XElement(ns + "KyKKhaiThue",
                                    new XElement(ns + "kieuKy", "M"),
                                    new XElement(ns + "kyKKhai", period),
                                    new XElement(ns + "kyKKhaiTuNgay", D(from)),
                                    new XElement(ns + "kyKKhaiDenNgay", D(to))),
                                new XElement(ns + "ngayLapTKhai", now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))),
                            new XElement(ns + "NNT",
                                new XElement(ns + "mst", payer.TaxCode.Trim()),
                                new XElement(ns + "tenNNT", payer.Name),
                                new XElement(ns + "dchiNNT", payer.Address ?? "")))),
                    main,
                    appendix)));
        var sb = new StringBuilder();
        using (var w = XmlWriter.Create(new StringWriterUtf8(sb), new XmlWriterSettings { Indent = true, Encoding = new UTF8Encoding(false) }))
            doc.Save(w);
        return sb.ToString();
    }

    private sealed class StringWriterUtf8(StringBuilder sb) : StringWriter(sb, CultureInfo.InvariantCulture)
    {
        public override Encoding Encoding => new UTF8Encoding(false);
    }
}
