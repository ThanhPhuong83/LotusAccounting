using System.Xml.Linq;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Tests;

/// <summary>Tệp XML tờ khai 01/GTGT.</summary>
public class VatReturnXmlTests
{
    [Fact]
    public void Period_is_month_or_quarter_only()
    {
        Assert.Equal(("M", "02/2026"), VatReturnXml.PeriodOf(new DateTime(2026, 2, 1), new DateTime(2026, 2, 28)));
        Assert.Equal(("Q", "3/2026"), VatReturnXml.PeriodOf(new DateTime(2026, 7, 1), new DateTime(2026, 9, 30)));
        Assert.Throws<ErpException>(() => VatReturnXml.PeriodOf(new DateTime(2026, 2, 1), new DateTime(2026, 3, 31)));
        Assert.Throws<ErpException>(() => VatReturnXml.PeriodOf(new DateTime(2026, 2, 2), new DateTime(2026, 2, 28)));
    }

    [Fact]
    public void Xml_carries_taxpayer_period_and_indicators()
    {
        var values = PeriodEndRules.VatReturn(1_000, 20_000, 2_000, [(10m, 50_000m, 5_000m), (null, 3_000m, 0m)]);
        var xml = VatReturnXml.Build(new VatTaxpayer("0101234567", "Công ty Thử", "Hà Nội"), new DateTime(2026, 5, 1), new DateTime(2026, 5, 31), values, new DateTime(2026, 6, 10));
        Assert.StartsWith("<?xml version=\"1.0\" encoding=\"utf-8\"?>", xml, StringComparison.OrdinalIgnoreCase);
        var doc = XDocument.Parse(xml);
        XNamespace ns = VatReturnXml.Namespace;
        string V(string name) => doc.Descendants(ns + name).Single().Value;
        Assert.Equal("0101234567", V("mst"));
        Assert.Equal("Công ty Thử", V("tenNNT"));
        Assert.Equal("M", V("kieuKy"));
        Assert.Equal("05/2026", V("kyKKhai"));
        Assert.Equal("1000", V("ct22"));
        Assert.Equal("5000", V("ct33"));
        Assert.Equal("2000", V("ct40a")); // 5.000 − 2.000 − 1.000
        Assert.Equal("0", V("ct43"));
    }

    [Fact]
    public void Supplementary_xml_marks_version_office_and_agent()
    {
        var values = PeriodEndRules.VatReturn(0, 0, 0, [(10m, 10_000m, 1_000m)]);
        var payer = new VatTaxpayer("0101234567", "Công ty Thử", "Hà Nội");
        XNamespace ns = VatReturnXml.Namespace;
        var first = XDocument.Parse(VatReturnXml.Build(payer, new DateTime(2026, 7, 1), new DateTime(2026, 9, 30), values, new DateTime(2026, 10, 20)));
        Assert.Equal("C", first.Descendants(ns + "loaiTKhai").Single().Value);
        Assert.Equal("0", first.Descendants(ns + "soLan").Single().Value);
        Assert.Empty(first.Descendants(ns + "DLyThue"));
        var bs = XDocument.Parse(VatReturnXml.Build(payer, new DateTime(2026, 7, 1), new DateTime(2026, 9, 30), values, new DateTime(2026, 11, 2), 2,
            new TaxOfficeInfo("10101", "Chi cục Thuế khu vực I", "0109999999", "Đại lý Thuế A", "HĐ 01/2026", "Nguyễn Văn Ký")));
        string V(string name) => bs.Descendants(ns + name).Single().Value;
        Assert.Equal(("B", "2", "10101", "0109999999", "Nguyễn Văn Ký"), (V("loaiTKhai"), V("soLan"), V("maCQTNoiNop"), V("mstDLyThue"), V("nguoiKy")));
    }

    [Fact]
    public void Xml_requires_tax_code()
    {
        Assert.Throws<ErpException>(() => VatReturnXml.Build(new VatTaxpayer(" ", "A", null), new DateTime(2026, 5, 1), new DateTime(2026, 5, 31),
            new Dictionary<string, decimal>(), DateTime.Now));
    }
}
