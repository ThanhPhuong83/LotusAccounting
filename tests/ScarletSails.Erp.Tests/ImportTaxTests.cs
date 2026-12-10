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

    [Fact]
    public void Sales_excise_is_carved_out_of_the_price()
    {
        // Bia: giá bán chưa GTGT 1.650.000 đã gồm TTĐB 65% → giá tính thuế 1.000.000, TTĐB 650.000.
        var t = SalesTaxRules.Compute("Dòng 1", 1_650_000, 10, 65, null, null, null, null);
        Assert.Equal(65, t.ExciseRate);
        Assert.Equal(650_000, t.Excise);
        Assert.Equal(0, t.Export);
        // Xuất khẩu (GTGT 0%): mặc định không chịu TTĐB; thuế xuất khẩu 2% doanh số.
        var x = SalesTaxRules.Compute("Dòng 1", 10_000_000, 0, 65, null, null, 2, null);
        Assert.Null(x.ExciseRate);
        Assert.Equal(0, x.Excise);
        Assert.Equal(200_000, x.Export);
        // Ghi 0 = không chịu thuế (giữ 0, không lấy theo mặt hàng); số ghi tay thay số tự tính.
        Assert.Equal(0, SalesTaxRules.Compute("Dòng 1", 1_650_000, 10, 65, 0, null, null, null).ExciseRate);
        Assert.Equal(0, SalesTaxRules.Compute("Dòng 1", 1_650_000, 10, 65, 0, null, null, null).Excise);
        Assert.Equal(649_999, SalesTaxRules.Compute("Dòng 1", 1_650_000, 10, 65, null, 649_999, null, null).Excise);
        Assert.Contains("lớn hơn doanh số", Assert.Throws<ErpException>(() => SalesTaxRules.Compute("Dòng 1", 100, 10, null, null, 80, null, 30)).Message);
        Assert.Contains("từ 0 đến 999%", Assert.Throws<ErpException>(() => SalesTaxRules.Compute("Dòng 1", 100, 10, null, 1200, null, null, null)).Message);
    }

    [Fact]
    public void Sale_with_excise_posts_net_revenue_and_3332()
    {
        var beer = Wine with { ExciseRate = 65 };
        var l = TradeRules.ComputeLine(TradeTypes.Get("HD"), 1, new TradeLineInput(1, 1, null, null, 10, 165_000, null, null, 10, null, null, null), beer, null);
        l.SalesTax = SalesTaxRules.Compute("Dòng 1", l.NetVnd, l.VatRate, beer.ExciseRate, null, null, null, null);
        var p = TradeRules.BuildPostings(TradeTypes.Get("HD"), "131", [l]);
        string Find(string d, string c) => string.Join(",", p.Where(x => x.Debit == d && x.Credit == c).Select(x => x.Amount));
        Assert.Equal("1000000", Find("131", "5111"));     // doanh thu không gồm TTĐB
        Assert.Equal("650000", Find("131", "3332"));
        Assert.Equal("165000", Find("131", "33311"));     // GTGT tính trên giá đã gồm TTĐB
        var r = TradeRules.ComputeLine(TradeTypes.Get("TL"), 1, new TradeLineInput(1, 1, null, null, 2, 165_000, null, null, 10, null, null, null), beer, null);
        r.SalesTax = SalesTaxRules.Compute("Dòng 1", r.NetVnd, r.VatRate, beer.ExciseRate, null, null, null, null);
        var q = TradeRules.BuildPostings(TradeTypes.Get("TL"), "131", [r]);
        Assert.Equal(200_000, q.Single(x => x.Debit == "5212").Amount);
        Assert.Equal(130_000, q.Single(x => x.Debit == "3332" && x.Credit == "131").Amount);
    }

    [Fact]
    public void Open_purchase_order_import_taxes_are_estimated_from_last_import()
    {
        // 1.000 USD × 25.400 còn chưa nhận, 100 chai; lần nhập trước: NK 20%, TTĐB 65%, GTGT 10%, BVMT 2.000 đ / chai.
        var t = ImportTaxRules.Estimate(25_400_000.4m, 100, new(20, 65, 10, 2_000));
        Assert.Equal((25_400_000m, 5_080_000m, 19_812_000m, 200_000m), (t.CustomsValue, t.ImportTax, t.ExciseTax, t.EnvTax));
        Assert.Equal(5_049_200, t.Vat);   // (25,4 + 5,08 + 19,812 + 0,2) tr × 10%
        // Lần trước không thuế NK / TTĐB (máy móc), hàng KCT: chỉ còn GTGT / không có gì.
        Assert.Equal((0m, 0m, 1_250_000m), (ImportTaxRules.Estimate(12_500_000, 1, new(null, null, 10, 0)).ImportTax,
            ImportTaxRules.Estimate(12_500_000, 1, new(null, null, 10, 0)).ExciseTax, ImportTaxRules.Estimate(12_500_000, 1, new(null, null, 10, 0)).Vat));
        Assert.Equal(0, ImportTaxRules.Estimate(12_500_000, 1, new(null, null, null, 0)).Vat);
    }
}
