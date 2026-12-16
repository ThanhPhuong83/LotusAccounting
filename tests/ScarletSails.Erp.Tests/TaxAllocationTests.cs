using ScarletSails.Erp.Api.Domain;
using static ScarletSails.Erp.Api.Domain.TaxDebtRules;

namespace ScarletSails.Erp.Tests;

/// <summary>Tiền nộp thuế đã ghi kỳ (243) trừ đúng kỳ; hạn nộp thuế nhà thầu.</summary>
public class TaxAllocationTests
{
    private static readonly DateTime M1 = new(2026, 1, 31), M2 = new(2026, 2, 28);
    private static Obligation Ob(DateTime end, decimal a) => new(PeriodLabel('M', end), end, new DateTime(end.Year, end.Month + 1, 20), a, PeriodKey('M', end));

    [Fact]
    public void Keyed_payment_goes_to_its_period_before_earliest_due()
    {
        var r = Settle([Ob(M1, 100), Ob(M2, 50)], [new(new DateTime(2026, 3, 10), 50, PeriodKey('M', M2))], new DateTime(2026, 3, 15));
        Assert.Equal([100m, 0m], r.Rows.Select(x => x.Unpaid));
        Assert.Equal(0, r.Advance);
    }

    [Fact]
    public void Excess_moves_to_other_periods_and_unkeyed_keeps_due_order()
    {
        var r = Settle([Ob(M1, 100), Ob(M2, 50)], [new(new DateTime(2026, 2, 10), 70, PeriodKey('M', M2)), new(new DateTime(2026, 2, 11), 30)], new DateTime(2026, 3, 15));
        Assert.Equal([50m, 0m], r.Rows.Select(x => x.Unpaid));
    }

    [Fact]
    public void Payment_for_period_without_obligation_stays_advance()
    {
        var r = Settle([Ob(M1, 100)], [new(new DateTime(2026, 2, 10), 40, PeriodKey('M', M2))], new DateTime(2026, 2, 15));
        Assert.Equal(100, r.Rows[0].Unpaid);
        Assert.Equal(40, r.Advance);
    }

    [Fact]
    public void Held_payment_is_not_applied_to_any_period()
    {
        var r = Settle([Ob(M1, 100), Ob(M2, 50)], [new(new DateTime(2026, 2, 10), 30, null, true), new(new DateTime(2026, 2, 11), 20), new(new DateTime(2026, 2, 12), 5, PeriodKey('M', M2), true)],
            new DateTime(2026, 3, 15));
        Assert.Equal([80m, 45m], r.Rows.Select(x => x.Unpaid));
        Assert.Equal((0m, 30m), (r.Advance, r.Unassigned));
    }

    [Fact]
    public void Refund_is_taken_from_held_payment_too()
    {
        var r = Settle([Ob(M1, 100)], [new(new DateTime(2026, 2, 10), 30, null, true), new(new DateTime(2026, 2, 12), -10)], new DateTime(2026, 2, 15));
        Assert.Equal((100m, 20m), (r.Rows[0].Unpaid, r.Unassigned));
    }

    [Fact]
    public void Suggestion_fills_earliest_due_first_and_merges_same_period()
    {
        var y = PeriodKey('Y', new DateTime(2026, 12, 31));
        Settled Row(string key, DateTime due, decimal unpaid) => new(key, due, due, unpaid, 0, 0, null, 0, 0, unpaid, 0, 0, key);
        Settled[] rows = [Row(PeriodKey('M', M2), new(2026, 3, 20), 50), Row(PeriodKey('M', M1), new(2026, 2, 20), 100), Row(y, new(2027, 1, 30), 10), Row(y, new(2027, 3, 31), 15)];
        var s = SuggestPeriods(rows, [new(2, new(2026, 8, 2), 200), new(1, new(2026, 8, 1), 120)], 165);
        Assert.Equal([(1L, PeriodKey('M', M1), 100m), (1L, PeriodKey('M', M2), 20m), (2L, PeriodKey('M', M2), 30m), (2L, y, 15m)], s.Select(x => (x.VoucherId, x.Key, x.Amount)));
    }

    [Fact]
    public void Contractor_deadlines()
    {
        var d = new DateTime(2026, 8, 5);
        Assert.Equal(('D', d, new DateTime(2026, 8, 15)), ContractorPeriod(d, false));
        Assert.Equal(('M', new DateTime(2026, 8, 31), new DateTime(2026, 9, 20)), ContractorPeriod(d, true));
        Assert.Equal(new DateTime(2027, 1, 20), ContractorPeriod(new DateTime(2026, 12, 9), true).Due);
        Assert.Equal("Quý 4/2026", PeriodLabel('Q', new DateTime(2026, 12, 31)));
    }
}
