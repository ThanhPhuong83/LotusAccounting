using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Tests;

/// <summary>Kế hoạch sản xuất tổng thể (267): chia kỳ, số đề xuất, tồn cuối theo kỳ, hoạch định vật tư lấy đúng số đã chốt, giờ cần.</summary>
public class ProductionPlansTests
{
    private static readonly DateTime D0 = new(2026, 12, 14);   // thứ Hai
    private static DateTime D(int n) => D0.AddDays(n);

    private static MrpItem Item(int id, string code, decimal onHand = 0, decimal safety = 0, int lead = 0, decimal min = 0, decimal mult = 0, bool make = false)
        => new(id, code, onHand, safety, lead, min, mult, make);

    private static Dictionary<int, MrpItem> Items(params MrpItem[] x) => x.ToDictionary(i => i.ItemId);
    private static Dictionary<int, List<(DateTime, DateTime)>> Closed(int item, int from, int to) => new() { [item] = [(D(from), D(to))] };

    [Fact]
    public void Periods_are_weeks_from_monday_or_months_cut_by_range()
    {
        var w = ProductionPlans.Periods(new(2026, 12, 16), new(2026, 12, 30), "week");
        Assert.Equal([(16, 20), (21, 27), (28, 30)], w.Select(p => (p.Start.Day, p.End.Day)));
        var m = ProductionPlans.Periods(new(2026, 12, 16), new(2027, 2, 10), "month");
        Assert.Equal([new(2026, 12, 31), new(2027, 1, 31), new(2027, 2, 10)], m.Select(p => p.End));
        Assert.Throws<ErpException>(() => ProductionPlans.Periods(D(5), D(4), "week"));
        Assert.Throws<ErpException>(() => ProductionPlans.Periods(D(0), D(4), "day"));
        Assert.Throws<ErpException>(() => ProductionPlans.Periods(D(0), D(7 * 61), "week"));
    }

    [Fact]
    public void Suggestion_matches_proposal_example()
    {
        // Bàn tồn 50, tồn tối thiểu 20, nhu cầu 50 / 70 / 50 / 30 theo tuần → đề xuất 20 / 70 / 50 / 30.
        var periods = ProductionPlans.Periods(D0, D(27), "week");
        var demand = new[] { 50m, 70m, 50m, 30m }.Select((q, i) => new MrpFlow(1, D(i * 7 + 3), q, "SO", "s")).ToList();
        var r = Mrp.Run(D0, D(27), "day", Items(Item(1, "BAN", 50, 20, make: true)), [], demand, [], null, new MrpOptions { BucketOf = ProductionPlans.BucketOf(periods, D0) });
        var b = ProductionPlans.Balances(periods, D0, 50, r.Items[0].Lines);
        Assert.Equal([20m, 70m, 50m, 30m], b.Select(x => x!.Planned));
        Assert.All(b, x => Assert.Equal(20, x!.Ending));

        // Người lập sửa thành 40 / 50 / 50 / 30: tồn cuối 40, 20, 20, 20; phần mềm không tự thêm.
        var plan = new[] { 40m, 50m, 50m, 30m }.Select((q, i) => new MrpPlanQty(9, 1, D(i * 7), D(i * 7 + 6), q)).ToList();
        r = Mrp.Run(D0, D(27), "day", Items(Item(1, "BAN", 50, 20, make: true)), [], demand, [], null,
            new MrpOptions { Plan = plan, Closed = Closed(1, 0, 27), BucketOf = ProductionPlans.BucketOf(periods, D0) });
        b = ProductionPlans.Balances(periods, D0, 50, r.Items[0].Lines);
        Assert.Equal([40m, 20m, 20m, 20m], b.Select(x => x!.Ending));
        Assert.Equal([50m, 40m, 20m, 20m], b.Select(x => x!.Opening));
        Assert.All(r.Orders, o => Assert.Equal(9, o.PlanId));
        Assert.Equal((70m, 50m), (ProductionPlans.Hours([new(1, 0, 1)], 70)[1], ProductionPlans.Hours([new(1, 0, 1)], 50)[1]));
    }

    [Fact]
    public void Shortage_before_plan_goes_to_first_period_and_past_periods_are_empty()
    {
        // Kế hoạch từ tuần sau, đơn bán giao trong tuần này 30, tồn 10.
        var periods = ProductionPlans.Periods(D(7), D(20), "week");
        var r = Mrp.Run(D0, D(20), "day", Items(Item(1, "A", 10, make: true)), [], [new(1, D(2), 30, "SO", "s")], [], null,
            new MrpOptions { Closed = Closed(1, 0, 6), BucketOf = ProductionPlans.BucketOf(periods, D0) });
        var b = ProductionPlans.Balances(periods, D0, 10, r.Items[0].Lines);
        Assert.Equal((-20m, 20m, 0m), (b[0]!.Opening, b[0]!.Planned, b[0]!.Ending));
        Assert.Equal(0, b[1]!.Planned);
        Assert.True(Assert.Single(r.Orders).Late);
        // Đang ở giữa kế hoạch: tuần trước đã qua không có số dư.
        periods = ProductionPlans.Periods(D(-7), D(6), "week");
        b = ProductionPlans.Balances(periods, D(2), 10, [new(D(2), "OH", "", 0, 0, 10), new(D(2), "SO", "", 4, 0, 6)]);
        Assert.Null(b[0]);
        Assert.Equal((10m, 6m), (b[1]!.Opening, b[1]!.Ending));
    }

    [Fact]
    public void Firm_plan_is_taken_as_is_and_explodes_materials_from_period_start()
    {
        // Kế hoạch chốt 30 / tuần 2; nhu cầu 50 → không tự thêm trong khoảng kế hoạch, thiếu 20 đặt ngay sau kế hoạch, đánh dấu trễ.
        var plan = new List<MrpPlanQty> { new(7, 1, D(7), D(13), 30) };
        var items = Items(Item(1, "A", make: true), Item(2, "NVL", lead: 3));
        var r = Mrp.Run(D0, D(60), "day", items, [new(1, 2, 2)], [new(1, D(10), 50, "SO", "s")], [], null, new MrpOptions { Plan = plan, Closed = Closed(1, 0, 13) });
        var a = r.Orders.Where(o => o.ItemId == 1).ToList();
        Assert.Equal((30m, D(7), D(13), false, (int?)7), (a[0].Quantity, a[0].ReleaseDate, a[0].NeedDate, a[0].Late, a[0].PlanId));
        Assert.Equal((20m, D(14), true, (int?)null), (a[1].Quantity, a[1].NeedDate, a[1].Late, a[1].PlanId));
        // NVL của số kế hoạch phải có từ đầu kỳ 2.
        Assert.Equal((60m, D(7), D(4)), r.Orders.Where(o => o.ItemId == 2).Select(o => (o.Quantity, o.NeedDate, o.ReleaseDate)).First());
        // Thời gian làm dài hơn kỳ: bắt đầu trước kỳ.
        r = Mrp.Run(D0, D(60), "day", Items(Item(1, "A", lead: 10, make: true)), [], [], [], null, new MrpOptions { Plan = plan, Closed = Closed(1, 0, 13) });
        Assert.Equal((D(3), false), (r.Orders[0].ReleaseDate, r.Orders[0].Late));
        // Kỳ đang chạy dở: bắt đầu từ ngày tính, không coi là trễ.
        r = Mrp.Run(D(9), D(60), "day", Items(Item(1, "A", lead: 2, make: true)), [], [], [], null, new MrpOptions { Plan = plan, Closed = Closed(1, 7, 13) });
        Assert.Equal((D(9), false), (r.Orders[0].ReleaseDate, r.Orders[0].Late));
    }

    [Fact]
    public void Postponed_shortage_disappears_when_supply_arrives_before_window_ends()
    {
        var r = Mrp.Run(D0, D(30), "day", Items(Item(1, "A", 5)), [], [new(1, D(2), 10, "SO", "s")], [new(1, D(6), 10, "PO", "p")], null, new MrpOptions { Closed = Closed(1, 0, 9) });
        Assert.Empty(r.Orders);
        Assert.Equal(5, r.Items[0].Ending);
        // Không có khoảng giữ: đặt bù ngay như trước nay.
        r = Mrp.Run(D0, D(30), "day", Items(Item(1, "A", 5)), [], [new(1, D(2), 10, "SO", "s")], [new(1, D(6), 10, "PO", "p")]);
        Assert.Equal(5, Assert.Single(r.Orders).Quantity);
        // Khoảng giữ dài hơn kỳ hoạch định: không đề xuất.
        r = Mrp.Run(D0, D(30), "day", Items(Item(1, "A")), [], [new(1, D(2), 10, "SO", "s")], [], null, new MrpOptions { Closed = Closed(1, 0, 40) });
        Assert.Empty(r.Orders);
    }

    [Fact]
    public void Remaining_to_order_never_negative()
    {
        Assert.Equal(15, ProductionPlans.ToOrder(40, 25));
        Assert.Equal(0, ProductionPlans.ToOrder(40, 60));
        Assert.Empty(ProductionPlans.Hours([new(1, 2, 1)], 0));
        Assert.Equal(7, ProductionPlans.Hours([new(1, 2, 0.5m), new(1, 0, 0.5m)], 5)[1]);
    }
}
