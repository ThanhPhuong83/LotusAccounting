using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Tests;

/// <summary>Công đoạn sản xuất (162): lịch năng lực trung tâm, lập lịch lùi / tiến, rải tải, giờ còn phải làm, giá định mức từ quy trình, phân bổ theo giờ.</summary>
public class RoutingTests
{
    // 02/03/2026 là thứ hai.
    private static DateTime D(int day) => new(2026, 3, day);

    private static WorkCalendar Cal(string code, int units = 1, decimal eff = 100, int queue = 0, string days = "1111100", DateTime[]? holidays = null,
        Dictionary<DateTime, decimal>? ex = null, Downtime[]? down = null) =>
        new(new WorkCenterSpec(1, code, units, 8, 1, eff, days, queue), holidays ?? [], ex, down);

    [Fact]
    public void Calendar_capacity_uses_work_days_holidays_exceptions_and_downtime()
    {
        var c = Cal("WC", units: 2, eff: 50, holidays: [D(4)], ex: new() { [D(7)] = 4 },
            down: [new Downtime(D(3).AddHours(8), D(3).AddHours(12)), new Downtime(D(9), D(10).AddHours(12))]);
        Assert.Equal(8m, c.NormalDaily);              // 2 máy × 8 giờ × 50%
        Assert.Equal(8m, c.Capacity(D(2)));
        Assert.Equal(6m, c.Capacity(D(3)));           // dừng 4 giờ × 50%
        Assert.Equal(0m, c.Capacity(D(4)));           // ngày lễ
        Assert.Equal(4m, c.Capacity(D(7)));           // thứ bảy ngoại lệ
        Assert.Equal(0m, c.Capacity(D(8)));           // chủ nhật
        Assert.Equal(4m, c.Capacity(D(9)));           // dừng cả ngày: tối đa 8 giờ một máy
        Assert.Equal(8m, c.DowntimeHours(D(10)));     // 12 giờ dừng nhưng một máy một ngày tối đa 8
        Assert.Equal(4m, c.Rate(D(2), 1));            // công đoạn dùng 1 trong 2 máy
    }

    [Fact]
    public void Backward_schedule_keeps_queue_and_move_days_between_operations()
    {
        var a = Cal("A");
        var b = Cal("B", queue: 1);
        ScheduleOp[] ops = [new(10, a, 12, 1, 1), new(20, b, 4, 1, 0)];
        var r = Routing.Schedule(ops, D(2), D(6));
        Assert.False(r.Late);
        Assert.Equal((D(2), D(3)), (r.Ops[0].Start, r.Ops[0].End));   // 12 giờ trên máy 8 giờ / ngày
        Assert.Equal((D(6), D(6)), (r.Ops[1].Start, r.Ops[1].End));   // thứ 4 chuyển, thứ 5 chờ
        // Không kịp (ngày sớm nhất 03/03) → lập tiến, đánh dấu trễ, sang tuần sau.
        var late = Routing.Schedule(ops, D(3), D(6));
        Assert.True(late.Late);
        Assert.Equal((D(3), D(4)), (late.Ops[0].Start, late.Ops[0].End));
        Assert.Equal((D(9), D(9)), (late.Ops[1].Start, late.Ops[1].End));
        // Không có ngày phải xong → tiến từ ngày lệnh.
        Assert.Equal(D(2), Routing.Schedule(ops, D(2), null).Ops[0].Start);
    }

    [Fact]
    public void Short_operations_share_a_day_and_non_working_days_are_skipped()
    {
        var a = Cal("A", holidays: [D(5)]);
        var r = Routing.Schedule([new(10, a, 4, 1, 0), new(20, a, 2, 1, 0)], D(2), D(6));
        Assert.All(r.Ops, o => Assert.Equal((D(6), D(6)), (o.Start, o.End)));
        // Ngày phải xong là chủ nhật → lùi về thứ sáu; 10 giờ qua ngày lễ thứ năm sang thứ tư.
        var s = Routing.Schedule([new(10, a, 10, 1, 0)], D(2), D(8));
        Assert.Equal((D(4), D(6)), (s.Ops[0].Start, s.Ops[0].End));
        // Trung tâm không có ngày làm việc nào.
        var none = Cal("X", days: "0000000");
        Assert.Throws<ErpException>(() => Routing.Schedule([new(10, none, 1, 1, 0)], D(2), D(6)));
    }

    [Fact]
    public void Load_is_spread_by_daily_capacity_and_overdue_goes_to_first_day()
    {
        var a = Cal("A", holidays: [D(3)]);
        var r = Routing.Spread(new LoadOp(1, a, 1, D(2), D(4), 12), D(1), D(31), out var overdue);
        Assert.False(overdue);
        Assert.Equal(6m, r[D(2)]);
        Assert.Equal(6m, r[D(4)]);
        Assert.False(r.ContainsKey(D(3)));
        var tail = Routing.Spread(new LoadOp(1, a, 1, D(2), D(4), 12), D(3), D(31), out _);
        Assert.Equal(12m, tail[D(4)]);
        var past = Routing.Spread(new LoadOp(1, a, 1, D(2), D(4), 5), D(9), D(13), out overdue);
        Assert.True(overdue);
        Assert.Equal(5m, past[D(9)]);
    }

    [Fact]
    public void Remaining_hours_suggested_hours_and_progress()
    {
        Assert.Equal(12m, Routing.Remaining(2, 0.1m, 100, 0, 0, false, false));    // chưa báo: chuẩn bị + 100 × 0,1
        Assert.Equal(4m, Routing.Remaining(2, 0.1m, 100, 55, 5, true, false));     // còn 40
        Assert.Equal(0m, Routing.Remaining(2, 0.1m, 100, 10, 0, true, true));      // đã kết thúc
        Assert.Equal((8m, 16m), Routing.Suggest(2, 0.1m, 2, 55, 5, true));
        Assert.Equal((6m, 12m), Routing.Suggest(2, 0.1m, 2, 55, 5, false));
        Assert.Null(Routing.ProgressProblem([new(10, 60, 2), new(20, 60, 0), new(30, 10, 0)]));
        Assert.Contains("Công đoạn 20", Routing.ProgressProblem([new(10, 50, 0), new(20, 51, 0)]));
    }

    [Fact]
    public void Standard_cost_from_routing_spreads_setup_over_lot()
    {
        var c = Routing.StandardCost([new RoutingStep(2, 0.1m, 2, 50_000, 100_000, 30_000)], 100);
        Assert.Equal(0.12m, c.MachineHours);
        Assert.Equal(0.24m, c.LaborHours);
        Assert.Equal(12_000m, c.Labor);
        Assert.Equal(12_000m, c.Machine);
        Assert.Equal(3_600m, c.Overhead);
        Assert.Throws<ErpException>(() => Routing.StandardCost([], 0));
    }

    [Fact]
    public void Common_costs_shared_by_operation_hours()
    {
        CostEntry[] costs = [new("621", 1, 600), new("621", 2, 200), new("622", null, 300), new("627", null, 100)];
        CostPoolSpec[] pools = [new(1, "manual", 0, 0, 10, "A"), new(2, "manual", 0, 0, 5, "B")];
        var hours = new Dictionary<int, (decimal Labor, decimal Machine)> { [1] = (10, 30), [2] = (20, 10) };
        // 622 theo giờ công (1/3 – 2/3), 627 theo giờ máy (3/4 – 1/4).
        var mixed = PeriodEndRules.CostPools(costs, [], pools, true, "hours", false, hours);
        Assert.Equal(175m, mixed[0].Shared);
        Assert.Equal(225m, mixed[1].Shared);
        var machine = PeriodEndRules.CostPools(costs, [], pools, true, "machine-hours", false, hours);
        Assert.Equal(300m, machine[0].Shared);
        Assert.Equal(100m, machine[1].Shared);
        var e = Assert.Throws<ErpException>(() => PeriodEndRules.CostPools(costs, [], pools, true, "labor-hours"));
        Assert.Contains("giờ công", e.Message);
    }
}
