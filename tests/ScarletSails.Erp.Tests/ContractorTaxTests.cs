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
}
