using ScarletSails.Erp.Api.Domain;
using Xunit;
using static ScarletSails.Erp.Api.Domain.TaxDebtRules;

namespace ScarletSails.Erp.Tests;

public class TaxDebtRulesTests
{
    private static DateTime D(int m, int d) => new(2026, m, d);

    [Fact]
    public void Payment_on_or_before_due_date_has_no_late_interest()
    {
        var r = Settle([new Obligation("03/2026", D(3, 31), D(4, 20), 100_000_000)], [new Payment(D(4, 20), 100_000_000)], D(5, 31));
        var x = Assert.Single(r.Rows);
        Assert.Equal((100_000_000m, 0m, 0m, 0m, 0), (x.Paid, x.PaidLate, x.Interest, x.Unpaid, x.OverdueDays));
    }

    [Fact]
    public void Late_days_run_from_day_after_due_to_day_before_payment()
    {
        // Hạn 20/4, nộp 25/4 → chậm từ 21/4 đến 24/4 = 4 ngày × 0,03% × 100 tr = 120.000
        Assert.Equal(4, DaysLate(D(4, 20), D(4, 25)));
        Assert.Equal(0, DaysLate(D(4, 20), D(4, 21)));
        var r = Settle([new Obligation("03/2026", D(3, 31), D(4, 20), 100_000_000)], [new Payment(D(4, 25), 100_000_000)], D(5, 31));
        Assert.Equal((100_000_000m, 4, 120_000m), (r.Rows[0].PaidLate, r.Rows[0].LateDays, r.Rows[0].Interest));
    }

    [Fact]
    public void Payments_settle_earliest_due_first_and_unpaid_rest_accrues_until_view_date()
    {
        var r = Settle(
            [new Obligation("02/2026", D(2, 28), D(3, 20), 30_000_000), new Obligation("01/2026", D(1, 31), D(2, 20), 50_000_000)],
            [new Payment(D(3, 10), 60_000_000)], D(3, 31));
        Assert.Equal(new[] { "01/2026", "02/2026" }, r.Rows.Select(x => x.Period));
        var jan = r.Rows[0];
        Assert.Equal((50_000_000m, 17, 255_000m, 0m), (jan.PaidLate, jan.LateDays, jan.Interest, jan.Unpaid)); // 21/2 → 9/3 = 17 ngày
        var feb = r.Rows[1];
        Assert.Equal((10_000_000m, 0m, 20_000_000m, 11, 66_000m), (feb.Paid, feb.PaidLate, feb.Unpaid, feb.OverdueDays, feb.AccruingInterest));
    }

    [Fact]
    public void Negative_period_becomes_advance_and_payments_after_view_date_are_ignored()
    {
        var r = Settle(
            [new Obligation("01/2026", D(1, 31), D(2, 20), 10_000_000), new Obligation("02/2026", D(2, 28), D(3, 20), -4_000_000)],
            [new Payment(D(2, 10), 10_000_000), new Payment(D(5, 1), 1_000_000)], D(3, 31));
        var x = Assert.Single(r.Rows);
        Assert.Equal((10_000_000m, 0m, 0m), (x.Paid, x.Unpaid, x.PaidLate));
        Assert.Equal(4_000_000m, r.Advance);
    }

    [Fact]
    public void Refund_reduces_earlier_payments()
    {
        var r = Settle([new Obligation("01/2026", D(1, 31), D(2, 20), 10_000_000)], [new Payment(D(2, 10), 12_000_000), new Payment(D(2, 15), -2_000_000)], D(3, 31));
        Assert.Equal((10_000_000m, 0m, 0m), (r.Rows[0].Paid, r.Rows[0].Unpaid, r.Advance));
    }

    [Fact]
    public void Cit_settlement_is_due_end_of_third_month_after_year_end()
    {
        Assert.Equal(new DateTime(2027, 3, 31), TaxDebtRules.CitSettlementDue(2026));
        Assert.Equal(new DateTime(2025, 3, 31), TaxDebtRules.CitSettlementDue(2024));
    }
}
