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

    [Theory]
    [InlineData(100, 0, 80, 0)]          // không có chênh lệch quyết toán
    [InlineData(80, 20, 80, 0)]          // tạm nộp 80 / 100 = đủ 80 %
    [InlineData(60, 40, 80, 20)]         // cần 80, đã tạm nộp 60 → thiếu 20 (hạn như quý 4), 20 còn lại hạn quyết toán
    [InlineData(0, 100, 80, 80)]         // không tạm nộp quý nào
    [InlineData(60, 40, 75, 15)]         // tỷ lệ 75 %
    [InlineData(100, -10, 80, 0)]        // quyết toán giảm
    public void Cit_prepay_shortfall(decimal quarterly, decimal settlement, decimal min, decimal expected)
        => Assert.Equal(expected, TaxDebtRules.CitPrepayShortfall(quarterly, settlement, min));

    [Fact]
    public void Cit_shortfall_accrues_interest_from_q4_deadline()
    {
        // Quyết toán 2026 phải nộp thêm 40 tr, trong đó 20 tr là phần tạm nộp thiếu (hạn 30/01/2027), nộp cả 40 tr ngày 31/03/2027.
        var r = TaxDebtRules.Settle([new("thiếu", new DateTime(2026, 12, 31), TaxDebtRules.CitQ4Due(2026), 20_000_000),
                                     new("quyết toán", new DateTime(2026, 12, 31), TaxDebtRules.CitSettlementDue(2026), 20_000_000)],
            [new(new DateTime(2027, 3, 31), 40_000_000)], new DateTime(2027, 4, 1));
        Assert.Equal(59, r.Rows[0].LateDays);                       // 31/01 → 30/03
        Assert.Equal(TaxDebtRules.Interest(20_000_000, 59), r.Rows[0].Interest);
        Assert.Equal(0, r.Rows[1].Interest);
    }
}
