using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

/// <summary>Điều hành xưởng (274): OEE, thời gian chạy, giờ công.</summary>
public class OeeTests
{
    private static readonly DateTime D = new(2026, 12, 17);
    private static DateTime T(double h) => D.AddHours(h);

    [Fact]
    public void Worked_example_in_the_proposal()
    {
        // Ca 6h–14h, nghỉ có kế hoạch 1 giờ, dừng chờ vật tư 1 giờ; chạy 6 giờ, làm 100, đạt 95, giờ chuẩn 0,05 giờ một sản phẩm.
        var window = new Span(T(6), T(14));
        var run = new OeeRun([new Span(T(6), T(9)), new Span(T(10), T(13))], T(13), 100, 95, 100 * 0.05 * 60);
        var s = Oee.Compute(window, 60, true, [run], [new OeeDown(new Span(T(9), T(10)), false)]);
        Assert.Equal((85.7m, 83.3m, 95m, 67.9m), (s.Availability, s.Performance, s.Quality, s.Value));
        Assert.Equal(60, s.Unplanned);
    }

    [Fact]
    public void Planned_downtime_is_not_a_loss_and_overtime_caps_availability()
    {
        var window = new Span(T(6), T(14));
        var s = Oee.Compute(window, 0, true, [new OeeRun([new Span(T(6), T(13))], T(13), 10, 10, 420)], [new OeeDown(new Span(T(13), T(14)), true)]);
        Assert.Equal(100m, s.Availability);
        var over = Oee.Compute(window, 120, true, [new OeeRun([new Span(T(6), T(14))], T(14), 10, 10, 480)], []);
        Assert.Equal(100m, over.Availability);
        Assert.Null(Oee.Compute(window, 0, false, [], []).Availability);
    }

    [Fact]
    public void Sums_are_added_before_dividing()
    {
        var a = new OeeSum(400, 300, 300, 10, 10, 0);
        var b = new OeeSum(100, 100, 50, 10, 5, 0);
        Assert.Equal((80m, 87.5m, 75m), (a.Add(b).Availability, a.Add(b).Performance, a.Add(b).Quality));
        Assert.Null(a.Add(new OeeSum(null, 0, 0, 0, 0, 0)).Availability);
    }

    [Fact]
    public void Running_time_skips_pauses_and_labor_follows_presence()
    {
        var run = Oee.Running(T(6), T(10), [("pause", T(7)), ("resume", T(8)), ("pause", T(9)), ("resume", T(9.5))]);
        Assert.Equal(150, run.Sum(r => r.Minutes));
        var labor = Oee.LaborMinutes(run, [(1, new Span(T(5), T(11))), (2, new Span(T(8), T(9))), (2, new Span(T(9.5), T(12)))]);
        Assert.Equal((150d, 90d), (labor[1], labor[2]));
    }

    [Fact]
    public void Night_shift_crosses_midnight()
    {
        var w = Oee.Windows(D, D, [("C3", TimeSpan.FromHours(22), TimeSpan.FromHours(6), 30)], _ => true);
        Assert.Equal(new Span(T(22), T(30)), Assert.Single(w).Shift.Window);
    }

    [Fact]
    public void Chia_so_lam_theo_gio_co_mat_tong_khop()
    {
        var r = Oee.Shares(new Dictionary<int, double> { [2] = 60, [1] = 180, [3] = 0 }, 100, 5);
        Assert.Equal([(1, 75m, 3.75m), (2, 25m, 1.25m)], r);
        var odd = Oee.Shares(new Dictionary<int, double> { [1] = 1, [2] = 1, [3] = 1 }, 10, 1);
        Assert.Equal(10m, odd.Sum(x => x.Qty));
        Assert.Equal(1m, odd.Sum(x => x.Defect));
        Assert.Equal(3.334m, odd[2].Qty);
        Assert.All(odd, x => Assert.True(x.Defect <= x.Qty));
    }
}
