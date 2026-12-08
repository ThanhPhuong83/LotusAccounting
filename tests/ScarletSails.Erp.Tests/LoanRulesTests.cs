using ScarletSails.Erp.Api.Domain;
using Xunit;
using static ScarletSails.Erp.Api.Domain.LoanRules;

namespace ScarletSails.Erp.Tests;

public class LoanRulesTests
{
    private static DateTime D(int y, int m, int d) => new(y, m, d);

    [Fact]
    public void Due_dates_keep_the_payment_day_and_clamp_to_month_end()
    {
        Assert.Equal(D(2026, 2, 28), DueDate(D(2026, 1, 31), 1, null));
        Assert.Equal(D(2026, 3, 31), DueDate(D(2026, 1, 31), 2, null));
        Assert.Equal(D(2026, 2, 25), DueDate(D(2026, 1, 10), 1, 25));
    }

    [Fact]
    public void Equal_principal_splits_principal_and_charges_interest_on_actual_days()
    {
        var s = Schedule(120_000_000, 12, D(2026, 1, 15), 12, null, "equal_principal");
        Assert.Equal(12, s.Count);
        Assert.All(s, i => Assert.Equal(10_000_000m, i.Principal));
        Assert.Equal(1_223_014m, s[0].Interest);       // 120 tr × 12% × 31 ngày / 365
        Assert.Equal(1_012_603m, s[1].Interest);       // 110 tr × 12% × 28 ngày / 365
        Assert.Equal(0m, s[^1].Closing);
        Assert.Equal(D(2027, 1, 15), s[^1].DueDate);
    }

    [Fact]
    public void Annuity_pays_the_same_amount_each_month_and_clears_the_loan()
    {
        var s = Schedule(100_000_000, 12, D(2026, 1, 10), 12, null, "annuity");
        Assert.Equal(1_000_000m, s[0].Interest);       // 1%/tháng
        Assert.Equal(8_884_879m, s[0].Payment);
        Assert.All(s.Take(11), i => Assert.Equal(8_884_879m, i.Payment));
        Assert.Equal(100_000_000m, s.Sum(i => i.Principal));
        Assert.Equal(0m, s[^1].Closing);
        Assert.InRange(s[^1].Payment, 8_884_800m, 8_884_950m);
    }

    [Fact]
    public void Bullet_repays_principal_at_the_end_only()
    {
        var s = Schedule(50_000_000, 10, D(2026, 1, 1), 3, null, "bullet");
        Assert.Equal(new[] { 0m, 0m, 50_000_000m }, s.Select(i => i.Principal));
        Assert.All(s, i => Assert.True(i.Interest > 0));
        Assert.Empty(Schedule(50_000_000, 10, D(2026, 1, 1), 3, null, "none"));
    }

    [Fact]
    public void Interest_follows_the_daily_principal_balance()
    {
        // 100 tr; trả 40 tr ngày 11/3 → 10 ngày × 100 tr + 21 ngày × 60 tr; 10%/năm
        Assert.Equal(619_178m, Interest(100_000_000, [(D(2026, 3, 11), -40_000_000m)], D(2026, 3, 1), D(2026, 3, 31), 10));
        // giải ngân 50 tr ngày 20/3 → 12 ngày
        Assert.Equal(164_384m, Interest(0, [(D(2026, 3, 20), 50_000_000m)], D(2026, 3, 1), D(2026, 3, 31), 10));
        // thay đổi trước kỳ được cộng vào dư đầu; thay đổi sau kỳ bỏ qua
        Assert.Equal(Interest(30_000_000, [], D(2026, 4, 1), D(2026, 4, 30), 10),
            Interest(0, [(D(2026, 3, 5), 30_000_000m), (D(2026, 5, 2), -30_000_000m)], D(2026, 4, 1), D(2026, 4, 30), 10));
    }

    [Fact]
    public void Overdue_principal_compares_planned_and_repaid_up_to_the_view_date()
    {
        var s = Schedule(120_000_000, 12, D(2026, 1, 15), 12, null, "equal_principal");
        Assert.Equal(10_000_000m, OverduePrincipal(s, 20_000_000, D(2026, 4, 20)));   // đến hạn 3 kỳ (30 tr), mới trả 20 tr
        Assert.Equal(0m, OverduePrincipal(s, 20_000_000, D(2026, 4, 15)));            // ngày đến hạn kỳ 3 chưa tính quá hạn
    }
}
