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

    [Fact]
    public void Losses_are_carried_oldest_first_within_five_years()
    {
        var losses = new List<(int, decimal)> { (2020, 50), (2022, 30), (2024, 40) };
        var usages = new List<(int, decimal)> { (2023, 20), (2026, 60) };
        // 2023 dùng 20 của lỗ 2020; 2026: lỗ 2020 hết hạn (cuối 2025) → dùng 30 của 2022 rồi 30 của 2024.
        Assert.Equal(70, CitRules.LossAvailable(losses, usages, 2026));
        var s = CitRules.LossSchedule(losses, usages, 2026);
        Assert.Equal(new[] { 2022, 2024 }, s.Select(x => x.LossYear));
        Assert.Equal((0m, 30m, 0m), (s[0].UsedBefore, s[0].UsedThisYear, s[0].Remaining));
        Assert.Equal((0m, 30m, 10m), (s[1].UsedBefore, s[1].UsedThisYear, s[1].Remaining));
    }

    [Fact]
    public void Loss_in_its_last_carry_year_has_nothing_left_for_later_years()
    {
        var losses = new List<(int, decimal)> { (2021, 100) };
        var usages = new List<(int, decimal)> { (2026, 40) };
        var s = CitRules.LossSchedule(losses, usages, 2026);
        Assert.Equal(40, s[0].UsedThisYear);
        Assert.Equal(0, s[0].Remaining);
        Assert.Equal(2026, s[0].LastYear);
        Assert.Equal(0, CitRules.LossAvailable(losses, usages, 2027));
    }

    [Fact]
    public void Usage_beyond_available_losses_is_reported_as_overflow()
    {
        var (_, overflow) = CitRules.AllocateLosses([(2024, 10m)], [(2025, 25m)]);
        Assert.Equal(15, overflow[2025]);
    }
}
