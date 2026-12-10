using System.Xml.Linq;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;
using Xunit;

namespace ScarletSails.Erp.Tests;

public class TaxDeclarationXmlTests
{
    private static readonly XNamespace Ns = VatReturnXml.Namespace;
    private static readonly VatTaxpayer Payer = new("0101234567", "Công ty Rượu Á", "Hà Nội");
    private static readonly DateTime From = new(2026, 3, 1), To = new(2026, 3, 31), Now = new(2026, 4, 5);

    [Fact]
    public void Excise_return_has_header_rows_totals_and_material_appendix()
    {
        var xml = TaxDeclarationXml.Excise(Payer, From, To,
            [new("Rượu vang", "Chai", 110, 181_500_000, 110_000_000, 65, 1_650_000, 69_850_000), new("Bia", "Lon", 1000, 20_000_000, 15_384_615, 30, 0, 4_615_385)],
            [new("Cồn", "Lít", "SP", 200, 13_000_000, 75, 1_650_000)], Now);
        var doc = XDocument.Parse(xml);
        var tk = doc.Descendants(Ns + "TKhaiThue").Single();
        Assert.Equal((TaxDeclarationXml.ExciseFormCode, "M", "03/2026", "01/03/2026"),
            (tk.Element(Ns + "maTKhai")!.Value, tk.Descendants(Ns + "kieuKy").Single().Value, tk.Descendants(Ns + "kyKKhai").Single().Value,
             tk.Descendants(Ns + "kyKKhaiTuNgay").Single().Value));
        Assert.Equal("0101234567", doc.Descendants(Ns + "mst").Single().Value);
        var rows = doc.Descendants(Ns + "ChiTietHHDVu").ToList();
        Assert.Equal(2, rows.Count);
        Assert.Equal(["1", "Rượu vang", "Chai", "110", "181500000", "110000000", "65", "1650000", "69850000"], rows[0].Elements().Select(e => e.Value));
        var total = doc.Element(Ns + "HSoThueDTu")!.Descendants(Ns + "CTieuTKhaiChinh").Single().Element(Ns + "tongCong")!;
        Assert.Equal(("1650000", "74465385"), (total.Element(Ns + "ct8")!.Value, total.Element(Ns + "ct9")!.Value));
        var mat = doc.Descendants(Ns + "ChiTietNLieu").Single();
        Assert.Equal(["1", "Cồn", "Lít", "SP", "200", "13000000", "75", "1650000"], mat.Elements().Select(e => e.Value));
        // Không có nguyên liệu: không có phụ lục.
        Assert.Empty(XDocument.Parse(TaxDeclarationXml.Excise(Payer, From, To, [new("Bia", "Lon", 1, 1, 1, 30, 0, 0)], [], Now)).Descendants(Ns + "PLuc"));
    }

    [Fact]
    public void Resource_return_rows_and_month_only()
    {
        var doc = XDocument.Parse(TaxDeclarationXml.Resource(Payer, From, To,
            [new("Cát xây dựng", "m3", 1234.5m, 120_000, 10, 14_814_000), new("Đá", "m3", 100, 200_000, 7, 1_400_000)], Now));
        Assert.Equal(TaxDeclarationXml.ResourceFormCode, doc.Descendants(Ns + "maTKhai").Single().Value);
        Assert.Equal(["1", "Cát xây dựng", "m3", "1234.5", "120000", "10", "14814000"], doc.Descendants(Ns + "ChiTietTaiNguyen").First().Elements().Select(e => e.Value));
        Assert.Equal("16214000", doc.Descendants(Ns + "tongCong").Single().Element(Ns + "ct7")!.Value);
        Assert.Throws<ErpException>(() => TaxDeclarationXml.Resource(Payer, From, new DateTime(2026, 4, 30), [], Now));
        Assert.Contains("mã số thuế", Assert.Throws<ErpException>(() => TaxDeclarationXml.Resource(Payer with { TaxCode = " " }, From, To, [], Now)).Message);
    }
}
