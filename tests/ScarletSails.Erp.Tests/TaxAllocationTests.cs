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
    public void Contractor_deadlines()
    {
        var d = new DateTime(2026, 8, 5);
        Assert.Equal(('D', d, new DateTime(2026, 8, 15)), ContractorPeriod(d, false));
        Assert.Equal(('M', new DateTime(2026, 8, 31), new DateTime(2026, 9, 20)), ContractorPeriod(d, true));
        Assert.Equal(new DateTime(2027, 1, 20), ContractorPeriod(new DateTime(2026, 12, 9), true).Due);
        Assert.Equal("Quý 4/2026", PeriodLabel('Q', new DateTime(2026, 12, 31)));
    }
}
