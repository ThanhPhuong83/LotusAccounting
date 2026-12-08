using ScarletSails.Erp.Api.Domain;
using Xunit;

namespace ScarletSails.Erp.Tests;

public class CitRulesTests
{
    [Fact]
    public void Profit_without_adjustments_is_taxed_directly()
    {
        var r = CitRules.Compute(100_000_000, 0, 0, 0, 0, 0, 20);
        Assert.Equal(100_000_000, r.TaxableIncome);
        Assert.Equal(20_000_000, r.Tax);
    }

    [Fact]
    public void Nondeductible_expense_increases_and_nontaxable_income_decreases_taxable_income()
    {
        var r = CitRules.Compute(100_000_000, 15_000_000, 5_000_000, 0, 0, 0, 20);
        Assert.Equal(110_000_000, r.Taxable);
        Assert.Equal(22_000_000, r.Tax);
    }

    [Fact]
    public void Exempt_income_and_loss_are_capped_by_positive_income()
    {
        var r = CitRules.Compute(30_000_000, 0, 0, 10_000_000, 50_000_000, 50_000_000, 20);
        Assert.Equal(10_000_000, r.Exempt);
        Assert.Equal(20_000_000, r.LossUsed);
        Assert.Equal(0, r.TaxableIncome);
        Assert.Equal(0, r.Tax);
    }

    [Fact]
    public void Loss_used_cannot_exceed_loss_still_available()
    {
        var r = CitRules.Compute(100_000_000, 0, 0, 0, 40_000_000, 25_000_000, 20);
        Assert.Equal(25_000_000, r.LossUsed);
        Assert.Equal(15_000_000, r.Tax);
    }

    [Fact]
    public void Accounting_loss_gives_no_tax_even_with_nondeductible_items_below_the_loss()
    {
        var r = CitRules.Compute(-50_000_000, 10_000_000, 0, 5_000_000, 0, 0, 20);
        Assert.Equal(-40_000_000, r.Taxable);
        Assert.Equal(0, r.Exempt);
        Assert.Equal(0, r.Tax);
    }

    [Fact]
    public void Tax_rounds_half_away_from_zero()
    {
        Assert.Equal(3, CitRules.Compute(15, 0, 0, 0, 0, 0, 20).Tax);
        Assert.Equal(2, CitRules.Compute(12, 0, 0, 0, 0, 0, 17).Tax);
    }
}
