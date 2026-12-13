using System.Xml.Linq;
using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

/// <summary>Phiếu xuất kho điện tử (176): mẫu số 6, ký hiệu N / B, nội dung và XML theo QĐ 1233/QĐ-CT mục d (03/XKNB) / e (04/HGĐL).</summary>
public class EInvoiceStockTests
{
    private static readonly EInvoiceParty Sender = new("Công ty A", "0101112221", "1 Phố Huế, Hà Nội", null, null, null);

    private static EInvoiceTransport Internal() => new("LĐĐ 01/12 điều hàng kho HN → kho HCM", null, null, null, "Nguyễn Văn Kho",
        "Trần Lái", "29C-123.45", "Kho HN, 1 Phố Huế", "Chi nhánh HCM", null, "Kho HCM, 2 Lê Lợi", "Lê Nhận", ShowPrice: false);

    private static EInvoiceTransport Agency() => new(null, "HĐĐL 05/2026", new DateTime(2026, 1, 5), "VC 09", "Nguyễn Văn Kho",
        "Trần Lái", "29C-123.45", "Kho HN, 1 Phố Huế", "Đại lý B", "0102223334", "Kho đại lý B", null);

    private static EInvoiceStockDoc Doc(string serial, EInvoiceTransport t, EInvoiceRelation? rel = null) => new("6", serial, null, new DateTime(2026, 12, 10), "VND", 1,
        Sender, t, [new EInvoiceStockLine(1, "VT01", "Xi măng", "Bao", 10, 85_000, 850_000), new EInvoiceStockLine(2, null, "Thép", "Kg", 2.5m, 20_000, 50_000)], "Theo phiếu chuyển kho CK001", rel);

    [Theory]
    [InlineData("6", "K26NAA", null)]
    [InlineData("6", "C26BAB", null)]
    [InlineData("6", "K26TAA", "chữ thứ 4")]
    [InlineData("1", "K26NAA", "mẫu số 6")]
    [InlineData("2", "C26BAA", "mẫu số 6")]
    [InlineData("4", "K26NAA", "Mẫu số")]
    public void SeriesError_template_6_uses_letters_N_B(string template, string serial, string? error)
    {
        var e = EInvoiceRules.SeriesError(template, serial);
        if (error is null) Assert.Null(e);
        else Assert.Contains(error, e);
    }

    [Fact]
    public void Kind_follows_serial_letter()
    {
        Assert.True(EInvoiceStockRules.IsAgency("K26BAA"));
        Assert.False(EInvoiceStockRules.IsAgency("K26NAA"));
        Assert.Equal("04/HGĐL", EInvoiceStockRules.FormCode("K26BAA"));
        Assert.Equal("03/XKNB", EInvoiceStockRules.FormCode("K26NAA"));
        Assert.Equal(EInvoiceStockRules.AgencyTitle, EInvoiceStockRules.Title("C26BAA"));
        Assert.False(EInvoiceStockRules.IsStockSerial("K26TAA"));
    }

    [Fact]
    public void Valid_docs_have_no_errors()
    {
        Assert.Empty(EInvoiceStockRules.Validate(Doc("K26NAA", Internal())));
        Assert.Empty(EInvoiceStockRules.Validate(Doc("K26BAA", Agency())));
    }

    [Fact]
    public void Internal_requires_order_vehicle_addresses()
    {
        var t = Internal() with { OrderRef = null, Vehicle = " ", FromAddress = null, ToAddress = null };
        var e = EInvoiceStockRules.Validate(Doc("K26NAA", t));
        Assert.Contains(e, x => x.Contains("lệnh điều động"));
        Assert.Contains(e, x => x.Contains("phương tiện"));
        Assert.Contains(e, x => x.Contains("kho xuất"));
        Assert.Contains(e, x => x.Contains("kho nhận"));
    }

    [Fact]
    public void Agency_requires_contract_carrier_and_agent_tax_code()
    {
        var t = Agency() with { ContractNo = null, ContractDate = null, Carrier = null, ReceiverName = null, ReceiverTaxCode = null };
        var e = EInvoiceStockRules.Validate(Doc("K26BAA", t));
        Assert.Contains(e, x => x.Contains("số hợp đồng kinh tế"));
        Assert.Contains(e, x => x.Contains("ngày hợp đồng"));
        Assert.Contains(e, x => x.Contains("người vận chuyển"));
        Assert.Contains(e, x => x.Contains("đại lý nhận hàng"));
        Assert.Contains(e, x => x.Contains("mã số thuế đại lý"));
        Assert.Contains(EInvoiceStockRules.Validate(Doc("K26BAA", Agency() with { ContractDate = new DateTime(2026, 12, 11) })), x => x.Contains("sau ngày lập"));
    }

    [Fact]
    public void Validate_checks_template_year_lines_and_lengths()
    {
        var d = Doc("K25NAA", Internal() with { Vehicle = new string('x', 51), ReceiverTaxCode = "123" }) with { TemplateCode = "1", Lines = [new EInvoiceStockLine(1, null, "A", null, 0, 0, 0)] };
        var e = EInvoiceStockRules.Validate(d);
        Assert.Contains(e, x => x.Contains("mẫu số 6"));
        Assert.Contains(e, x => x.Contains("năm lập"));
        Assert.Contains(e, x => x.Contains("Phương tiện vận chuyển tối đa 50"));
        Assert.Contains(e, x => x.Contains("không đúng dạng"));
        Assert.Contains(e, x => x.Contains("số lượng phải lớn hơn 0"));
    }

    [Fact]
    public void Adjust_is_not_supported_replace_is()
    {
        var adj = new EInvoiceRelation("adjust", "6", "K26NAA", 3, new DateTime(2026, 12, 1));
        Assert.Contains(EInvoiceStockRules.Validate(Doc("K26NAA", Internal(), adj)), x => x.Contains("phiếu thay thế"));
        var rep = new EInvoiceRelation("replace", "6", "K26NAA", 3, new DateTime(2026, 12, 1));
        Assert.Empty(EInvoiceStockRules.Validate(Doc("K26NAA", Internal(), rep)));
        Assert.Contains(EInvoiceStockRules.Validate(Doc("K26NAA", Internal(), rep with { IssueDate = new DateTime(2026, 12, 11) })), x => x.Contains("Ngày lập phải từ"));
    }

    private static string[] Names(XElement e) => e.Elements().Select(x => x.Name.LocalName).ToArray();

    [Fact]
    public void Xml_internal_follows_section_d_order_without_price_or_total()
    {
        var x = EInvoiceStockRules.BuildXml(Doc("K26NAA", Internal())).Root!;
        var tt = x.Element("DLHDon")!.Element("TTChung")!;
        Assert.Equal(["PBan", "THDon", "KHMSHDon", "KHHDon", "SHDon", "NLap", "DVTTe", "MSTTCGP"], Names(tt));
        Assert.Equal("2.1.1", tt.Element("PBan")!.Value);
        Assert.Equal(EInvoiceStockRules.InternalTitle, tt.Element("THDon")!.Value);
        Assert.Equal("6", tt.Element("KHMSHDon")!.Value);
        var nd = x.Element("DLHDon")!.Element("NDHDon")!;
        Assert.Equal(["NBan", "NMua", "DSHHDVu"], Names(nd));
        Assert.Equal(["Ten", "MST", "LDDNBo", "DChi", "HVTNXHang", "TNVChuyen", "PTVChuyen"], Names(nd.Element("NBan")!));
        Assert.Equal(["Ten", "DChi", "HVTNNHang"], Names(nd.Element("NMua")!));
        var line = nd.Element("DSHHDVu")!.Elements("HHDVu").First();
        Assert.Equal(["TChat", "STT", "MHHDVu", "THHDVu", "DVTinh", "SLuong"], Names(line));
        Assert.Null(x.Descendants("TToan").FirstOrDefault());
        Assert.Null(x.Descendants("TSuat").FirstOrDefault());
    }

    [Fact]
    public void Xml_internal_shows_price_when_asked()
    {
        var x = EInvoiceStockRules.BuildXml(Doc("K26NAA", Internal() with { ShowPrice = true })).Root!;
        var line = x.Descendants("HHDVu").Last();
        Assert.Equal(["TChat", "STT", "THHDVu", "DVTinh", "SLuong", "DGia", "ThTien"], Names(line));
        Assert.Equal("2.5", line.Element("SLuong")!.Value);
        Assert.Equal("50000", line.Element("ThTien")!.Value);
    }

    [Fact]
    public void Xml_agency_follows_section_e_order_with_price()
    {
        var x = EInvoiceStockRules.BuildXml(Doc("K26BAA", Agency())).Root!;
        var nd = x.Element("DLHDon")!.Element("NDHDon")!;
        Assert.Equal(["Ten", "MST", "HDKTSo", "HDKTNgay", "DChi", "HVTNXHang", "TNVChuyen", "HDSo", "PTVChuyen"], Names(nd.Element("NBan")!));
        Assert.Equal("2026-01-05", nd.Element("NBan")!.Element("HDKTNgay")!.Value);
        Assert.Equal(["Ten", "MST", "DChi"], Names(nd.Element("NMua")!));
        Assert.Equal("0102223334", nd.Element("NMua")!.Element("MST")!.Value);
        var line = nd.Descendants("HHDVu").First();
        Assert.Equal("85000", line.Element("DGia")!.Value);
        Assert.Equal("850000", line.Element("ThTien")!.Value);
        Assert.Equal(EInvoiceStockRules.AgencyTitle, x.Descendants("THDon").Single().Value);
    }

    [Fact]
    public void Xml_replace_carries_related_block()
    {
        var rep = new EInvoiceRelation("replace", "6", "K26NAA", 3, new DateTime(2026, 12, 1));
        var x = EInvoiceStockRules.BuildXml(Doc("K26NAA", Internal(), rep)).Root!;
        var r = x.Descendants("TTHDLQuan").Single();
        Assert.Equal("1", r.Element("TCHDon")!.Value);
        Assert.Equal("00000003", r.Element("SHDCLQuan")!.Value);
        Assert.Equal("K26NAA", r.Element("KHHDCLQuan")!.Value);
        Assert.NotNull(r.Element("LDDCTThe"));
    }

    [Fact]
    public void Foreign_currency_adds_exchange_rate()
    {
        var x = EInvoiceStockRules.BuildXml(Doc("K26NAA", Internal()) with { Currency = "USD", ExchangeRate = 25_400 }).Root!;
        Assert.Equal("25400", x.Descendants("TGia").Single().Value);
    }
}
