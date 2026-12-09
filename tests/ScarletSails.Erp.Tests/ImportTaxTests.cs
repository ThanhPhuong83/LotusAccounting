using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;
using Xunit;

namespace ScarletSails.Erp.Tests;

public class ImportTaxTests
{
    private static readonly ItemInfo Wine = new(1, "RUOU01", "Rượu vang", "Chai", "goods", null, null, null, null, 0, true);
    private static readonly ImportTaxRules.Input Auto = new(null, null, null, null, null, null, null);

    [Fact]
    public void Taxes_chain_customs_value_import_excise_env_then_vat()
    {
        // 1.000 USD × 25.000 = 25 tr; NK 10% = 2,5 tr; TTĐB 35% × 27,5 tr = 9.625.000; BVMT 100.000; GTGT 10% × 37.225.000.
        var t = ImportTaxRules.Compute("Dòng 1", 1000, 25_000, 10, Auto with { ImportRate = 10, ExciseRate = 35, EnvTax = 100_000 });
        Assert.Equal(25_000_000, t.CustomsValue);
        Assert.Equal(2_500_000, t.ImportTax);
        Assert.Equal(9_625_000, t.ExciseTax);
        Assert.Equal(37_225_000, t.VatBase);
        Assert.Equal(3_722_500, t.Vat);
        Assert.Equal(2_500_000 + 9_625_000 + 100_000, t.Cost);
    }

    [Fact]
    public void Amounts_from_declaration_replace_computed_ones()
    {
        // Trị giá hải quan cộng phí vận chuyển; thuế NK theo tờ khai (lệch làm tròn) → TTĐB, GTGT tính trên số ghi tay.
        var t = ImportTaxRules.Compute("Dòng 1", 1000, 25_000, 8, Auto with { CustomsValue = 26_000_000, ImportRate = 10, ImportTax = 2_600_001, ExciseRate = 10 });
        Assert.Equal(26_000_000, t.CustomsValue);
        Assert.Equal(2_600_001, t.ImportTax);
        Assert.Equal(2_860_000, t.ExciseTax);            // (26.000.000 + 2.600.001) × 10% = 2.860.000,1
        Assert.Equal(31_460_001, t.VatBase);
        Assert.Equal(2_516_800, t.Vat);                  // 8% × 31.460.001 = 2.516.800,08
        var manual = ImportTaxRules.Compute("Dòng 1", 1000, 25_000, 10, Auto with { Vat = 2_500_000 });
        Assert.Equal(2_500_000, manual.Vat);
        Assert.Equal(0, ImportTaxRules.Compute("Dòng 1", 1000, 25_000, null, Auto).Vat);   // không chịu thuế GTGT
    }

    [Fact]
    public void Invalid_amounts_and_rates_are_rejected()
    {
        Assert.Contains("không được âm", Assert.Throws<ErpException>(() => ImportTaxRules.Compute("Dòng 2", 10, 1, 10, Auto with { ImportTax = -1 })).Message);
        Assert.Contains("không có số lẻ", Assert.Throws<ErpException>(() => ImportTaxRules.Compute("Dòng 2", 10, 1, 10, Auto with { CustomsValue = 10.5m })).Message);
        Assert.Contains("từ 0 đến 999%", Assert.Throws<ErpException>(() => ImportTaxRules.Compute("Dòng 2", 10, 1, 10, Auto with { ExciseRate = 1000 })).Message);
        Assert.Contains("KCT", Assert.Throws<ErpException>(() => ImportTaxRules.Compute("Dòng 2", 10, 1, null, Auto with { Vat = 5 })).Message);
    }

    [Fact]
    public void Import_line_posts_taxes_into_stock_and_vat_to_33312()
    {
        var l = TradeRules.ComputeLine(TradeTypes.Get("MH"), 1, new TradeLineInput(1, 1, null, null, 100, 10, null, null, 10, null, null, null), Wine, null, 2);
        TradeRules.Convert([l], 25_000);
        var im = ImportTaxRules.Compute("Dòng 1", l.Net, 25_000, l.VatRate, Auto with { ImportRate = 20, ExciseRate = 35 });
        l = l with { VatAmount = 0 };
        l.Import = im;
        l.VatVnd = im.Vat;
        var p = TradeRules.BuildPostings(TradeTypes.Get("MH"), "331", [l]);
        string Find(string d, string c) => string.Join(",", p.Where(x => x.Debit == d && x.Credit == c).Select(x => x.Amount));
        Assert.Equal("25000000", Find("1561", "331"));            // 1.000 USD → nợ người bán
        Assert.Equal("5000000", Find("1561", "3333"));            // NK 20%
        Assert.Equal("10500000", Find("1561", "3332"));           // TTĐB 35% × 30 tr
        Assert.Equal("4050000", Find("1331", "33312"));           // GTGT 10% × 40,5 tr
        Assert.DoesNotContain(p, x => x.Debit == "1331" && x.Credit == "331");
        Assert.DoesNotContain(p, x => x.Credit == "3338");        // BVMT = 0 → bỏ
        Assert.Equal(15_500_000, l.TaxCost);
    }

    [Fact]
    public void Import_vat_is_input_not_output_vat()
    {
        Assert.True(VoucherRules.IsVatLine("1331", "33312"));   // ghi tay thuế GTGT hàng nhập khẩu: dòng thuế đầu vào
        Assert.False(VoucherRules.IsVatLine("1121", "33312"));  // nộp thuế GTGT hàng nhập khẩu: không phải dòng thuế
        Assert.True(VoucherRules.IsVatLine("1111", "33311"));
        Assert.False(VoucherRules.IsVatLine("33311", "1331"));
        var i = Array.IndexOf(VatReturnXml.Indicators, "23a");
        Assert.Equal(["24", "23a", "24a", "25"], VatReturnXml.Indicators[(i - 1)..(i + 3)]);
    }
}
