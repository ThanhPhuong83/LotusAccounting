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

    [Fact]
    public void Bank_schedule_rows_become_installments_with_running_balance()
    {
        var plan = FromRows(100_000_000, [new(D(2026, 3, 25), 40_000_000, 800_000), new(D(2026, 2, 25), 30_000_000, 1_000_000), new(D(2026, 4, 25), 30_000_000, 400_000)]);
        Assert.Equal(new[] { 1, 2, 3 }, plan.Select(i => i.Seq));
        Assert.Equal(D(2026, 2, 25), plan[0].DueDate);
        Assert.Equal((100_000_000m, 70_000_000m), (plan[0].Opening, plan[0].Closing));
        Assert.Equal((70_000_000m, 30_000_000m, 0m), (plan[1].Opening, plan[1].Closing, plan[2].Closing));
        Assert.Equal(10_000_000m, OverduePrincipal(plan, 20_000_000, D(2026, 3, 1)));
    }

    [Fact]
    public void Bank_schedule_rows_are_validated()
    {
        Assert.Null(ValidateRows([new(D(2026, 2, 25), 10, 1), new(D(2026, 3, 25), 0, 1)]));
        Assert.Contains("từ 1 đến 600", ValidateRows([]));
        Assert.Contains("Kỳ 2: ngày trả phải sau", ValidateRows([new(D(2026, 3, 25), 10, 1), new(D(2026, 3, 25), 10, 1)]));
        Assert.Contains("không được âm", ValidateRows([new(D(2026, 3, 25), -1, 1)]));
        Assert.Contains("chưa có số gốc hoặc lãi", ValidateRows([new(D(2026, 3, 25), 0, 0)]));
        Assert.Contains("không có số lẻ", ValidateRows([new(D(2026, 3, 25), 10.5m, 0)]));
    }

    private static DateTime D(int m, int d) => new(2026, m, d);

    [Fact]
    public void Overdue_rate_defaults_to_150_percent_and_surcharge_is_the_gap()
    {
        Assert.Equal(15, LoanRules.OverdueRate(10, null));
        Assert.Equal(5, LoanRules.Surcharge(10, null));
        Assert.Equal(3, LoanRules.Surcharge(10, 13));
        Assert.Equal(0, LoanRules.Surcharge(10, 8));
    }

    [Fact]
    public void Overdue_principal_follows_schedule_and_repayments()
    {
        var plan = new List<LoanRules.Installment> { new(1, D(1, 10), 200, 100, 0, 100), new(2, D(2, 10), 100, 100, 0, 0) };
        var paid = new List<(DateTime, decimal)> { (D(1, 15), 100m) };
        Assert.Equal(0, LoanRules.OverdueOn(D(1, 10), plan, 0, paid));     // ngày đến hạn chưa quá hạn
        Assert.Equal(100, LoanRules.OverdueOn(D(1, 11), plan, 0, paid));
        Assert.Equal(0, LoanRules.OverdueOn(D(1, 15), plan, 0, paid));     // trả trong ngày → hết quá hạn ngày đó
        Assert.Equal(100, LoanRules.OverdueOn(D(2, 11), plan, 0, paid));
        Assert.Equal(0, LoanRules.OverdueOn(D(1, 11), plan, 100, []));     // đã trả trước ngày dùng phần mềm
    }

    [Fact]
    public void Penalty_interest_on_overdue_days()
    {
        var plan = new List<LoanRules.Installment> { new(1, D(1, 10), 1_000_000, 1_000_000, 0, 0) };
        var fn = LoanRules.OverdueFunc(plan, null, 1_000_000, 0, [(D(1, 21), -1_000_000m)]);
        // Quá hạn 11/01–20/01 (10 ngày) × 1.000.000 × 6% / 365 = 1.643,8.
        Assert.Equal(1_644, LoanRules.PenaltyInterest(fn, D(1, 1), D(1, 31), 6));
        Assert.Equal(D(1, 11), LoanRules.OverdueSince(fn, D(1, 1), D(1, 20)));
        Assert.Null(LoanRules.OverdueSince(fn, D(1, 1), D(1, 25)));
        // Không có lịch: sau ngày đáo hạn cả dư nợ là quá hạn; nguyên tệ 2 số lẻ.
        var noPlan = LoanRules.OverdueFunc([], D(3, 31), 50_000, 0, []);
        Assert.Equal(0, noPlan(D(3, 31)));
        Assert.Equal(50_000, noPlan(D(4, 1)));
        Assert.Equal(41.10m, LoanRules.PenaltyInterest(noPlan, D(4, 1), D(4, 30), 1, 2));   // 50.000 × 1% × 30 / 365
        Assert.Equal(205.48m, LoanRules.Interest(50_000, [], D(4, 1), D(4, 30), 5, 2));
    }

    [Fact]
    public void Late_interest_on_unpaid_scheduled_interest()
    {
        // Lãi theo lịch: kỳ 01/01 (trước ngày dùng phần mềm 05/01 — coi như đã trả), 01/02, 01/03, 01/04 mỗi kỳ 1.000.000.
        var plan = new List<LoanRules.Installment>
        {
            new(1, D(1, 1), 0, 0, 900_000, 0), new(2, D(2, 1), 0, 0, 1_000_000, 0), new(3, D(3, 1), 0, 0, 1_000_000, 0), new(4, D(4, 1), 0, 0, 1_000_000, 0),
        };
        var start = D(1, 5);
        List<(DateTime Date, decimal Amount)> paid = [(D(2, 1), 1_000_000m), (D(3, 10), 500_000m)];
        Assert.Equal(0, LoanRules.OverdueInterestOn(D(2, 2), plan, start, paid));            // trả đúng hạn
        Assert.Equal(0, LoanRules.OverdueInterestOn(D(3, 1), plan, start, paid));            // ngày đến hạn chưa quá hạn
        Assert.Equal(1_000_000, LoanRules.OverdueInterestOn(D(3, 2), plan, start, paid));
        Assert.Equal(500_000, LoanRules.OverdueInterestOn(D(3, 10), plan, start, paid));     // trả một phần trong ngày
        Assert.Equal(1_500_000, LoanRules.OverdueInterestOn(D(4, 2), plan, start, paid));
        // Lãi chậm trả tháng 3, 10%/năm: (8 ngày × 1.000.000 + 22 ngày × 500.000) × 10% / 365 = 5.205,5.
        Func<DateTime, decimal> fn = d => LoanRules.OverdueInterestOn(d, plan, start, paid);
        Assert.Equal(5_205, LoanRules.PenaltyInterest(fn, D(3, 1), D(3, 31), LoanRules.MaxLateInterestRate));
        Assert.Equal(0, LoanRules.PenaltyInterest(fn, D(3, 1), D(3, 31), 0));
        Assert.Equal(D(3, 2), LoanRules.OverdueSince(fn, start, D(3, 31)));
        // Tiền lãi còn phải trả từng kỳ: trừ dần từ kỳ sớm nhất (kỳ trước ngày dùng phần mềm = 0).
        Assert.Equal([0m, 0m, 500_000m, 1_000_000m], LoanRules.InterestLeft(plan, start, 1_500_000));
        Assert.Equal([0m, 0m, 0m, 0m], LoanRules.InterestLeft(plan, start, 5_000_000));
        Assert.Equal([0m, 1_000_000m, 1_000_000m, 1_000_000m], LoanRules.InterestLeft(plan, start, 0));
    }

    [Fact]
    public void Foreign_currency_schedule_keeps_cents()
    {
        var plan = LoanRules.Schedule(100_000, 6, D(2, 1), 10, null, "bullet", 2);
        Assert.Equal(460.27m, plan[0].Interest);                 // 100.000 × 6% × 28 / 365
        Assert.Equal(100_000, plan[^1].Principal);
        Assert.Null(LoanRules.ValidateRows([new(D(3, 1), 1_000.5m, 12.25m)], 2));
        Assert.Contains("số lẻ", LoanRules.ValidateRows([new(D(3, 1), 1_000.5m, 0)]));
    }

    [Fact]
    public void Unscheduled_loan_interest_falls_due_monthly_on_payment_day_or_at_maturity()
    {
        const decimal b = 1_200_000_000m;   // vay 10/01, đáo hạn 10/04, 12%/năm, không có lịch trả nợ
        List<(DateTime Date, decimal Change)> none = [];
        // Trả lãi ngày 25 hằng tháng: 25/01 (15 ngày), 25/02 (31), 25/03 (28), kỳ cuối 10/04 (16 ngày) — lãi = dư nợ × 12% × ngày / 365.
        var monthly = LoanRules.InterestDues(D(1, 10), D(4, 10), 25, b, none, 12);
        Assert.Equal([D(1, 25), D(2, 25), D(3, 25), D(4, 10)], monthly.Select(i => i.DueDate));
        Assert.Equal([5_917_808m, 12_230_137m, 11_046_575m, 6_312_329m], monthly.Select(i => i.Interest));
        Assert.All(monthly, i => Assert.Equal(0, i.Principal));
        // Trả bớt gốc 01/03: kỳ 25/02–24/03 tính trên dư nợ thực tế từng ngày.
        List<(DateTime Date, decimal Change)> repaid = [(D(3, 1), -200_000_000m)];
        Assert.Equal(LoanRules.Interest(b, repaid, D(2, 25), D(3, 24), 12), LoanRules.InterestDues(D(1, 10), D(4, 10), 25, b, repaid, 12)[2].Interest);
        Assert.Equal(9_468_493m, LoanRules.InterestDues(D(1, 10), D(4, 10), 25, b, repaid, 12)[2].Interest);

        // Không khai ngày trả lãi: cả lãi đến hạn khi đáo hạn (90 ngày); quá hạn chưa trả → lãi chậm trả 10%/năm từ 11/04.
        var once = Assert.Single(LoanRules.InterestDues(D(1, 10), D(4, 10), null, b, none, 12));
        Assert.Equal((D(4, 10), 35_506_849m), (once.DueDate, once.Interest));
        Func<DateTime, decimal> fn = d => LoanRules.OverdueInterestOn(d, [once], D(1, 1), []);
        Assert.Equal(0, fn(D(4, 10)));
        Assert.Equal(D(4, 11), LoanRules.OverdueSince(fn, D(1, 1), D(4, 20)));
        Assert.Equal(97_279, LoanRules.PenaltyInterest(fn, D(4, 1), D(4, 20), LoanRules.MaxLateInterestRate));

        // Không có ngày đáo hạn / lãi suất 0 → không có kỳ trả lãi.
        Assert.Empty(LoanRules.InterestDues(D(1, 10), null, 25, b, none, 12));
        Assert.Empty(LoanRules.InterestDues(D(1, 10), D(4, 10), 25, b, none, 0));
    }
}
