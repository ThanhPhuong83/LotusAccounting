using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

/// <summary>Xếp lịch công đoạn theo giờ máy còn trống (269).</summary>
public class FiniteScheduleTests
{
    private static readonly DateTime D0 = new(2026, 12, 14);   // thứ Hai
    private static DateTime D(int n) => D0.AddDays(n);
    private static WorkCalendar Cal(int id, int units = 1, decimal hours = 8, int queue = 0) => new(new WorkCenterSpec(id, $"T{id}", units, hours, 1, 100, "1111100", queue), []);
    private static Dictionary<int, WorkCalendar> Cals(params WorkCalendar[] c) => c.ToDictionary(x => x.Spec.Id);
    private static FiniteChain Chain(int id, int due, params FiniteOp[] ops) => new(id, id, 3, D0, D(due), ops);
    private static FiniteOp Op(int id, decimal load, int wc = 1, int machines = 1, int move = 0) => new(id, wc, load, machines, move);

    [Fact]
    public void Orders_do_not_share_the_same_hours()
    {
        var f = new FiniteSchedule(D0, Cals(Cal(1)));
        var r = f.Run([Chain(1, 3, Op(1, 16)), Chain(2, 3, Op(2, 12))], false);
        Assert.Equal((D(2), D(3)), (r[0].Ops[0].Start, r[0].Ops[0].End));
        Assert.Equal((D(0), D(1)), (r[1].Ops[0].Start, r[1].Ops[0].End));     // lùi vào hai ngày còn trống trước đó
        Assert.Equal((8m, 4m), (r[1].Ops[0].Days[D(1)], r[1].Ops[0].Days[D(0)]));
        Assert.All(Enumerable.Range(0, 7), i => Assert.True(f.Used(1, D(i)) <= 8));
    }

    [Fact]
    public void Falls_forward_and_reports_late_when_full()
    {
        var f = new FiniteSchedule(D0, Cals(Cal(1)));
        var r = f.Run([Chain(1, 1, Op(1, 16)), Chain(2, 1, Op(2, 10))], false);
        Assert.Equal((0, D(1)), (r[0].LateDays, r[0].End));
        Assert.Equal((D(2), D(3), 2), (r[1].Ops[0].Start, r[1].End, r[1].LateDays));
        Assert.Equal(2, r[1].Ops[0].WaitDays);
    }

    [Fact]
    public void Uses_gaps_between_other_orders_and_skips_weekend()
    {
        var f = new FiniteSchedule(D0, Cals(Cal(1)));
        f.Reserve(1, new Dictionary<DateTime, decimal> { [D(0)] = 5, [D(1)] = 8, [D(2)] = 6, [D(3)] = 8, [D(4)] = 7 });
        var r = f.Run([Chain(1, 20, Op(1, 8))], true)[0].Ops[0];
        Assert.Equal((D(0), D(7)), (r.Start, r.End));
        Assert.Equal([3m, 2m, 1m, 2m], new[] { D(0), D(2), D(4), D(7) }.Select(d => r.Days[d]));
    }

    [Fact]
    public void Same_result_as_infinite_schedule_when_alone()
    {
        var cals = Cals(Cal(1, 2), Cal(2, 1, 8, 1));
        var ops = new[] { Op(1, 20, 1, 2, 1), Op(2, 12, 2), Op(3, 6, 1) };
        var inf = Routing.Schedule(ops.Select((o, i) => new ScheduleOp(i, cals[o.CenterId], o.Load, o.Machines, o.MoveDays)).ToList(), D0, D(18));
        var fin = new FiniteSchedule(D0, cals).Run([Chain(1, 18, ops)], false)[0];
        Assert.Equal(inf.Ops.Select(o => (o.Start, o.End)), fin.Ops.Select(o => (o.Start, o.End)));
        var ahead = new FiniteSchedule(D0, cals).Run([Chain(1, 18, ops)], true)[0];
        Assert.Equal(Routing.Forward(ops.Select((o, i) => new ScheduleOp(i, cals[o.CenterId], o.Load, o.Machines, o.MoveDays)).ToList(), D0).Select(o => (o.Start, o.End)), ahead.Ops.Select(o => (o.Start, o.End)));
    }

    [Fact]
    public void Fixed_operations_keep_place_and_bound_the_rest()
    {
        var running = Op(1, 8) with { Fixed = true, Start = D(-2), End = D(1), Days = new Dictionary<DateTime, decimal> { [D(0)] = 4, [D(1)] = 4 } };
        var moved = Op(3, 8) with { Fixed = true, Start = D(4), End = D(4), Days = new Dictionary<DateTime, decimal> { [D(4)] = 8 } };
        var r = new FiniteSchedule(D0, Cals(Cal(1))).Run([Chain(1, 10, running, Op(2, 8), moved)], false)[0];
        Assert.Equal((D(3), D(3)), (r.Ops[1].Start, r.Ops[1].End));
        Assert.Equal((D(4), D(4), true), (r.Ops[2].Start, r.Ops[2].End, r.Ops[2].Fixed));
        Assert.False(r.Overlap);
        // Công đoạn giữa dài hơn khoảng trống: báo chồng lên công đoạn dời tay.
        Assert.True(new FiniteSchedule(D0, Cals(Cal(1))).Run([Chain(1, 10, running, Op(2, 40), moved)], false)[0].Overlap);
    }

    [Fact]
    public void Order_rule_puts_priority_then_due_then_order_date()
    {
        FiniteChain C(int id, int pr, int? due, int od) => new(id, id, pr, D(od), due is int d ? D(d) : null, []);
        var list = new[] { C(1, 3, 5, 0), C(2, 1, 9, 2), C(3, 3, null, 0), C(4, 3, 5, -1) };
        Assert.Equal([2, 4, 1, 3], FiniteSchedule.Order(list, "priority,due,order").Select(c => c.Key));
        Assert.Equal([4, 1, 2, 3], FiniteSchedule.Order(list, "due,priority,order").Select(c => c.Key).Where(k => k != 99));
        Assert.Equal([4, 1, 3, 2], FiniteSchedule.Order(list, "order,due,priority").Select(c => c.Key));
    }

    [Fact]
    public void Trying_another_center_leaves_the_plan_untouched()
    {
        var f = new FiniteSchedule(D0, Cals(Cal(1), Cal(2)));
        var r = f.Run([Chain(1, 1, Op(1, 16)), Chain(2, 1, Op(2, 10))], false);
        var t = f.Try(r[1], Op(2, 12, 2), false);
        Assert.Equal((0, D(1)), (t.LateDays, t.End));
        Assert.Equal((0m, 8m), (f.Used(2, D(0)), f.Used(1, D(2))));
    }

    [Fact]
    public void Impossible_center_returns_empty()
    {
        var off = new WorkCalendar(new WorkCenterSpec(1, "T1", 1, 8, 1, 100, "0000000", 0), []);
        Assert.Empty(new FiniteSchedule(D0, Cals(off)).Run([Chain(1, 5, Op(1, 8))], false)[0].Ops);
    }

    [Fact]
    public void Saved_day_plan_drives_load_and_lag_goes_to_the_last_day()
    {
        var plan = new Dictionary<DateTime, decimal> { [D(0)] = 2, [D(1)] = 8, [D(3)] = 6 };
        LoadOp L(decimal rem) => new(1, Cal(1), 1, D(0), D(3), rem);
        Assert.Equal([2m, 8m, 6m], Routing.Allocate(L(16), plan, D(0), D(9), out _).Values);
        Assert.Equal([8m, 8m], Routing.Allocate(L(16), plan, D(1), D(9), out _).Values);      // ngày đầu chưa làm: dồn vào ngày cuối
        Assert.Equal([7m], Routing.Allocate(L(7), plan, D(1), D(9), out _).Values);           // làm nhanh hơn lịch
        Assert.Equal(16m, Routing.Allocate(L(16), plan, D(7), D(9), out var late)[D(7)]);
        Assert.True(late);
        Assert.Equal(4, Routing.Allocate(L(16), null, D(0), D(9), out _).Count);              // chưa xếp: rải đều như trước
    }
}
