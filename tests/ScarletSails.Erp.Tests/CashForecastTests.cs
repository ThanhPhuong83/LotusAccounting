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
}
