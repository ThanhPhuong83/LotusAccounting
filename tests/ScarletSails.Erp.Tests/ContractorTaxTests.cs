using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Tests;

public class ContractorTaxTests
{
    [Fact]
    public void Gross_contract_service_5_5()
    {
        var r = ContractorTax.Compute("gross", 100_000_000m, 5, 5);
        Assert.Equal(new ContractorTax.Result(100_000_000m, 5_000_000m, 95_000_000m, 4_750_000m, 90_250_000m), r);
    }

    [Fact]
    public void Net_contract_grosses_up_to_the_same_taxes()
    {
        var r = ContractorTax.Compute("net", 90_250_000m, 5, 5);
        Assert.Equal(new ContractorTax.Result(100_000_000m, 5_000_000m, 95_000_000m, 4_750_000m, 90_250_000m), r);
        var royalty = ContractorTax.Compute("net", 9_000_000m, 0, 10);
        Assert.Equal(new ContractorTax.Result(10_000_000m, 0m, 10_000_000m, 1_000_000m, 9_000_000m), royalty);
    }

    [Fact]
    public void Net_rounding_keeps_contractor_amount_exact()
    {
        var r = ContractorTax.Compute("net", 12_345_678m, 3, 2);
        Assert.Equal(12_345_678m, r.CitRevenue - r.Cit);
        Assert.Equal(r.CitRevenue, r.VatRevenue - r.Vat);
        Assert.Equal(12_345_678m, r.NetPayable);
    }

    [Fact]
    public void Invalid_input_is_rejected()
    {
        Assert.Throws<ErpException>(() => ContractorTax.Compute("gross", 0, 5, 5));
        Assert.Throws<ErpException>(() => ContractorTax.Compute("gross", 1000, 100, 5));
        Assert.Throws<ErpException>(() => ContractorTax.Compute("x", 1000, 5, 5));
    }

    [Fact]
    public void Lines_balance_payable_to_net_amount()
    {
        var r = ContractorTax.Compute("gross", 100_000_000m, 5, 5);
        var a = new ContractorTax.Accounts("6427", "331", "33311", "3334", "1331");
        var lines = ContractorTax.Lines(r, a);
        decimal Net(string acc) => lines.Where(l => l.Debit == acc).Sum(l => l.Amount) - lines.Where(l => l.Credit == acc).Sum(l => l.Amount);
        Assert.Equal(95_000_000m, Net("6427"));
        Assert.Equal(5_000_000m, Net("1331"));
        Assert.Equal(-90_250_000m, Net("331"));
        Assert.Equal(-5_000_000m, Net("33311"));
        Assert.Equal(-4_750_000m, Net("3334"));
        Assert.True(lines.Single(l => l.Debit == "1331").IsVat);

        var noDeduct = ContractorTax.Lines(r, a with { InputVat = null });
        Assert.Equal(100_000_000m, noDeduct.Where(l => l.Debit == "6427").Sum(l => l.Amount));
        Assert.DoesNotContain(noDeduct, l => l.Debit == "1331");
    }

    [Fact]
    public void Declaration_renders_pdf()
    {
        var company = new PrintCompany("Công ty A", "Hà Nội", "0101234567", "Giám đốc", "KTT", null);
        var pdf = VoucherPrint.ContractorDeclaration(company, new DateTime(2026, 3, 1), new DateTime(2026, 3, 31),
            [new("ABC Ltd", null, "HD-01", "Dịch vụ", 100_000_000m, 5, 5_000_000m, 95_000_000m, 5, 4_750_000m)]);
        Assert.True(pdf.Length > 1000 && System.Text.Encoding.ASCII.GetString(pdf, 0, 4) == "%PDF");
    }

    [Fact]
    public void Foreign_gross_payable_in_currency()
    {
        var r = ContractorTax.Compute("gross", 250_000_000m, 5, 5);
        var a = new ContractorTax.Accounts("6427", "331", "33311", "3334", "1331");
        var l = ContractorTax.ForeignLines("gross", 10_000m, 25_000m, r, a);
        Assert.Equal([9_500m, 500m, 500m, 475m], l.Select(x => x.AmountFc).ToArray());
        Assert.Equal([237_500_000m, 12_500_000m, 12_500_000m, 11_875_000m], l.Select(x => x.AmountVnd).ToArray());
        Assert.Equal(9_025m, l.Where(x => x.Credit == "331").Sum(x => x.AmountFc) - l.Where(x => x.Debit == "331").Sum(x => x.AmountFc));
    }

    [Fact]
    public void Foreign_net_contractor_receives_exact_amount()
    {
        // 1.234,56 USD thực nhận, tỷ giá lẻ: thuế quy nguyên tệ làm tròn, phải trả vẫn đúng số thực nhận.
        var r = ContractorTax.Compute("net", decimal.Round(1_234.56m * 25_431.5m, 0), 5, 5);
        var l = ContractorTax.ForeignLines("net", 1_234.56m, 25_431.5m, r, new ContractorTax.Accounts("6427", "331", "33311", "3334", null));
        Assert.Equal(1_234.56m, l.Where(x => x.Credit == "331").Sum(x => x.AmountFc) - l.Where(x => x.Debit == "331").Sum(x => x.AmountFc));
        Assert.Equal(r.VatRevenue, l[0].AmountVnd);
    }

    [Fact]
    public void Deferred_deduction_omits_input_vat_line()
    {
        var r = ContractorTax.Compute("gross", 100_000_000m, 5, 5);
        var a = new ContractorTax.Accounts("6427", "331", "33311", "3334", "1331");
        var l = ContractorTax.Lines(r, a, deferVat: true);
        Assert.Equal([("6427", "331", 95_000_000m), ("331", "33311", 5_000_000m), ("331", "3334", 4_750_000m)], l.Select(x => (x.Debit, x.Credit, x.Amount)).ToArray());
        var fc = ContractorTax.ForeignLines("gross", 4_000m, 25_000m, r, a, deferVat: true);
        // Chi phí 3.800 USD; khấu trừ sau 200 USD (Nợ 1331 / Có 331) → còn phải trả 3.800 + 200 − 200 − 190 = 3.610 USD.
        Assert.Equal([3_800m, 200m, 190m], fc.Select(x => x.AmountFc).ToArray());
    }
}
