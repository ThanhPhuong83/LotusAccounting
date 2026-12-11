using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

/// <summary>Dự báo dòng tiền: chia kỳ, xếp khoản vào kỳ, số dư cuối kỳ.</summary>
public class CashForecastTests
{
    private static DateTime D(int y, int m, int d) => new(y, m, d);

    [Fact]
    public void Weekly_periods_are_seven_days_from_start()
    {
        var p = CashForecast.Periods(D(2026, 12, 8), "week", 3);
        Assert.Equal(D(2026, 12, 14), p[0].To);
        Assert.Equal(D(2026, 12, 15), p[1].From);
        Assert.Equal("22/12–28/12", p[2].Label);
    }

    [Fact]
    public void Monthly_first_period_runs_to_month_end()
    {
        var p = CashForecast.Periods(D(2026, 12, 8), "month", 3);
        Assert.Equal((D(2026, 12, 8), D(2026, 12, 31)), (p[0].From, p[0].To));
        Assert.Equal((D(2027, 1, 1), D(2027, 1, 31)), (p[1].From, p[1].To));
        Assert.Equal("T02/2027", p[2].Label);
    }

    [Fact]
    public void Items_go_to_their_period_overdue_into_first_and_running_balance()
    {
        var p = CashForecast.Periods(D(2026, 12, 8), "week", 2);
        CashItem[] items =
        [
            new("ar", 1, "KH", "A", "HD1", D(2026, 11, 1), 100),   // quá hạn → kỳ đầu
            new("ap", 2, "NCC", "B", "MH1", D(2026, 12, 10), 300),
            new("so", 1, "KH", "A", "SO1", D(2026, 12, 16), 50),
            new("po", 2, "NCC", "B", "PO1", D(2026, 12, 21), 20),
            new("ar", 1, "KH", "A", "HD2", D(2027, 3, 1), 999),    // ngoài khoảng
        ];
        var rows = CashForecast.Build(p, 150, items);
        Assert.Equal((150m, 100m, 300m, -50m), (rows[0].Opening, rows[0].ArIn, rows[0].ApOut, rows[0].Closing));
        Assert.Equal((-50m, 50m, 20m, -20m), (rows[1].Opening, rows[1].SoIn, rows[1].PoOut, rows[1].Closing));
        Assert.Equal(-1, CashForecast.PeriodOf(p, D(2027, 3, 1)));
    }

    [Fact]
    public void Thu_no_cho_vay_la_khoan_thu()
    {
        var p = CashForecast.Periods(D(2026, 12, 8), "week", 1);
        var r = CashForecast.Build(p, 100, [new("lend", null, "CV1", "B", "Khế ước CV1 kỳ 1", D(2026, 12, 10), 40), new("loan", null, "K1", "NH", "Khế ước K1", D(2026, 12, 11), 30)])[0];
        Assert.Equal((40m, 30m, 10m, 110m), (r.LendIn, r.LoanOut, r.Net, r.Closing));
        Assert.True(CashForecast.IsInflow("lend"));
    }
    [Fact]
    public void Recurring_items_repeat_monthly_quarterly_yearly_within_range()
    {
        var rent = new CashRecurringRule("Thuê nhà", "out", 10, "monthly", 31, D(2026, 1, 1), null);
        Assert.Equal(new[] { D(2026, 12, 31), D(2027, 1, 31), D(2027, 2, 28) }, CashForecast.Occurrences(rent, D(2026, 12, 8), D(2027, 3, 1)));
        var q = new CashRecurringRule("Phí quý", "out", 10, "quarterly", 5, D(2026, 2, 10), D(2026, 12, 31));
        Assert.Equal(new[] { D(2026, 5, 5), D(2026, 8, 5), D(2026, 11, 5) }, CashForecast.Occurrences(q, D(2026, 1, 1), D(2027, 12, 31)));   // 05/02 trước ngày bắt đầu
        var y = new CashRecurringRule("Bảo hiểm", "out", 10, "yearly", 15, D(2025, 6, 1), null);
        Assert.Equal(new[] { D(2026, 6, 15), D(2027, 6, 15) }, CashForecast.Occurrences(y, D(2026, 1, 1), D(2027, 12, 31)));
    }

    [Fact]
    public void Loans_taxes_and_recurring_flow_into_the_running_balance()
    {
        var p = CashForecast.Periods(D(2026, 12, 8), "week", 1);
        CashItem[] items =
        [
            new("loan", null, "K1", "NH", "Kỳ 3", D(2026, 12, 9), 11),
            new("tax", null, "33311", null, "GTGT", D(2026, 12, 10), 5),
            new("rin", null, null, null, "Cho thuê", D(2026, 12, 11), 30),
            new("rout", null, null, null, "Lương", D(2026, 12, 12), 40),
        ];
        var r = CashForecast.Build(p, 100, items)[0];
        Assert.Equal((11m, 5m, 30m, 40m, -26m, 74m), (r.LoanOut, r.TaxOut, r.RecIn, r.RecOut, r.Net, r.Closing));
        Assert.True(CashForecast.IsInflow("rin") && !CashForecast.IsInflow("loan"));
        Assert.Throws<ArgumentException>(() => CashForecast.Build(p, 0, [new("x", null, null, null, "?", D(2026, 12, 9), 1)]));
    }
    [Fact]
    public void Payroll_left_to_pay_and_monthly_estimates_follow_pay_day_and_insurance_due()
    {
        PayrollMonth[] months = [new(2026, 11, 100, 30, 2, 40, 0, 0)];
        var items = CashForecast.PayrollItems(months, D(2026, 12, 8), D(2027, 3, 31), 10, true);
        Assert.Equal(new[] { D(2026, 12, 10), D(2026, 12, 31), D(2027, 1, 10), D(2027, 1, 31), D(2027, 2, 10), D(2027, 2, 28), D(2027, 3, 10), D(2027, 3, 31) },
            items.Select(x => x.Date));
        Assert.Equal(new[] { 60m, 32m, 100m, 32m, 100m, 32m, 100m, 32m }, items.Select(x => x.Amount));
        Assert.All(items, x => Assert.Equal("pay", x.Kind));
        Assert.Contains("ước tính theo bảng lương 11/2026", items[2].Doc);
        Assert.Equal(D(2027, 2, 28), CashForecast.SalaryDue(2027, 1, 31));
    }

    [Fact]
    public void Payroll_overdue_is_optional_and_stale_payroll_is_not_projected()
    {
        PayrollMonth[] old = [new(2026, 10, 100, 30, 2, 0, 0, 0)];
        var withOverdue = CashForecast.PayrollItems(old, D(2026, 12, 8), D(2026, 12, 31), 10, true);
        Assert.Equal(new[] { D(2026, 11, 10), D(2026, 11, 30) }, withOverdue.Take(2).Select(x => x.Date));
        Assert.DoesNotContain(CashForecast.PayrollItems(old, D(2026, 12, 8), D(2026, 12, 31), 10, false), x => x.Date < D(2026, 12, 8));
        Assert.Empty(CashForecast.PayrollItems([new(2026, 6, 100, 30, 2, 100, 30, 2)], D(2026, 12, 8), D(2027, 3, 31), 10, true));
    }
}
