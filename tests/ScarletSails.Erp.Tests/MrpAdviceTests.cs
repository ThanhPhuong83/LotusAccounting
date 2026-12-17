using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

/// <summary>Giữ ổn định, nhắc điều chỉnh, truy nhu cầu (268).</summary>
public class MrpAdviceTests
{
    private static readonly DateTime D0 = new(2026, 12, 14);
    private static DateTime D(int n) => D0.AddDays(n);
    private static MrpItem Item(int id, decimal onHand = 0, decimal safety = 0, decimal min = 0, decimal mult = 0, bool make = false, int lead = 0) => new(id, $"I{id}", onHand, safety, lead, min, mult, make);
    private static MrpFlow Need(int day, decimal q, int doc = 1, int item = 1) => new(item, D(day), q, "SO", $"Đơn bán SO{doc}") { Doc = doc, Line = doc };
    private static MrpFlow Po(int day, decimal q, int doc = 10, int item = 1, decimal? total = null) => new(item, D(day), q, "PO", $"Đơn mua PO{doc}") { Doc = doc, Line = doc, Total = total };
    private static MrpResult Run(MrpItem item, MrpFlow[] needs, MrpFlow[] supplies, MrpAdviceRule? rule = null, int end = 60, string bucket = "day")
        => Mrp.Run(D0, D(end), bucket, new Dictionary<int, MrpItem> { [item.ItemId] = item }, [], needs, supplies, null, new MrpOptions { Advice = rule });

    [Fact]
    public void Off_by_default_still_proposes_extra()
    {
        var r = Run(Item(1), [Need(5, 100)], [Po(20, 100)]);
        Assert.Empty(r.Advices);
        Assert.Equal(100, Assert.Single(r.Orders).Quantity);
    }

    [Fact]
    public void Later_receipt_is_pulled_in_instead_of_a_new_proposal()
    {
        var r = Run(Item(1), [Need(5, 100)], [Po(20, 100)], new());
        Assert.Empty(r.Orders);
        var a = Assert.Single(r.Advices);
        Assert.Equal(("in", D(20), (DateTime?)D(5)), (a.Action, a.OldDate, a.NewDate));
        Assert.Contains("SO1", a.Reason);
        Assert.Equal(0, r.Items[0].Ending);
    }

    [Fact]
    public void Horizon_limits_pull_in()
    {
        var r = Run(Item(1), [Need(5, 100), Need(25, 100, 2)], [Po(20, 100)], new(0, 10));
        Assert.Equal((100m, D(5)), (r.Orders[0].Quantity, r.Orders[0].NeedDate));
        Assert.Single(r.Orders);
        var a = Assert.Single(r.Advices);                                   // đơn mua đó phục vụ nhu cầu ngày 25
        Assert.Equal(("out", (DateTime?)D(25)), (a.Action, a.NewDate));
    }

    [Fact]
    public void Early_receipt_is_pushed_out_and_small_gaps_ignored()
    {
        var a = Assert.Single(Run(Item(1), [Need(30, 50)], [Po(10, 50)], new(5)).Advices);
        Assert.Equal(("out", (DateTime?)D(30)), (a.Action, a.NewDate));
        Assert.Empty(Run(Item(1), [Need(13, 50)], [Po(10, 50)], new(5)).Advices);
        Assert.Single(Run(Item(1), [Need(15, 50)], [Po(10, 50)], new(5)).Advices);   // lệch đúng 5 ngày: không dưới ngưỡng
    }

    [Fact]
    public void Surplus_is_reduced_or_cancelled()
    {
        var r = Run(Item(1, onHand: 10), [Need(10, 100)], [Po(10, 120), Po(15, 40, 11)], new());
        Assert.Equal(["reduce", "cancel"], r.Advices.Select(a => a.Action));
        Assert.Equal((120m, 90m), (r.Advices[0].Quantity, r.Advices[0].NewQuantity));
        Assert.Equal((11, 0m), (r.Advices[1].Doc, r.Advices[1].NewQuantity));
    }

    [Fact]
    public void Reduce_keeps_lot_size_and_received_part()
    {
        // Dòng đặt 200, đã nhận 80, còn 120; chỉ cần 65: dư 55 nhưng bội số 50 → cả dòng còn 150, phần còn nhận 70.
        var a = Assert.Single(Run(Item(1, min: 100, mult: 50), [Need(10, 65)], [Po(10, 120, total: 200)], new()).Advices);
        Assert.Equal(("reduce", 70m), (a.Action, a.NewQuantity));
        // Không giảm được vì bội số.
        Assert.Empty(Run(Item(1, min: 100, mult: 50), [Need(10, 80)], [Po(10, 100)], new()).Advices);
    }

    [Fact]
    public void Safety_stock_and_demand_after_horizon_are_respected()
    {
        // Tồn an toàn 20: đơn mua giữ tồn, không thừa.
        Assert.Empty(Run(Item(1, safety: 20), [], [Po(0, 20)], new()).Advices);
        // Nhu cầu sau kỳ hoạch định: dời đến đó, không báo thừa.
        var a = Assert.Single(Run(Item(1), [Need(40, 50)], [Po(10, 50)], new(), end: 30).Advices);
        Assert.Equal(("out", (DateTime?)D(40)), (a.Action, a.NewDate));
    }

    [Fact]
    public void Overdue_receipts_are_flagged()
    {
        Assert.Equal("overdue", Assert.Single(Run(Item(1), [Need(0, 50)], [Po(-5, 50)], new(30)).Advices).Action);
        var a = Assert.Single(Run(Item(1), [Need(9, 50)], [Po(-5, 50)], new()).Advices);
        Assert.Equal(("out", (DateTime?)D(9)), (a.Action, a.NewDate));
    }

    [Fact]
    public void Same_bucket_is_not_advised_and_real_day_is_used_for_new_date()
    {
        Assert.Empty(Run(Item(1), [Need(8, 50)], [Po(11, 50)], new(), bucket: "week").Advices);
        var a = Assert.Single(Run(Item(1), [Need(9, 50)], [Po(22, 50)], new(), bucket: "week").Advices);
        Assert.Equal(D(9), a.NewDate);
    }

    [Fact]
    public void Planned_quantity_counts_before_judging_surplus()
    {
        // Cần 100 ngày 10, đơn mua 60: đề xuất thêm 40, đơn mua vẫn cần đủ.
        var r = Run(Item(1), [Need(10, 100)], [Po(10, 60)], new());
        Assert.Equal(40, Assert.Single(r.Orders).Quantity);
        Assert.Empty(r.Advices);
    }

    [Fact]
    public void Fence_moves_proposal_after_frozen_days()
    {
        var items = new Dictionary<int, MrpItem> { [1] = Item(1) };
        var opt = new MrpOptions { Closed = new Dictionary<int, List<(DateTime, DateTime)>> { [1] = [(D0, D(6))] } };
        var r = Mrp.Run(D0, D(60), "day", items, [], [Need(3, 10), Need(5, 5, 2)], [], null, opt);
        var o = Assert.Single(r.Orders);
        Assert.Equal((15m, D(7), true), (o.Quantity, o.NeedDate, o.Late));
        Assert.Equal(new MrpHeld(1, D(3), 10, D(7)), Assert.Single(r.Held));
        Assert.Null(Assert.Single(Mrp.Run(D0, D(5), "day", items, [], [Need(3, 10)], [], null, opt).Held).To);
    }

    [Fact]
    public void Pegging_follows_levels_both_ways_and_accumulates_delay()
    {
        // Thép (2) → bàn (1): lệnh MO7 làm 10 bàn xong ngày 12 cho SO1 (6, ngày 12), SO2 (4, ngày 20); thép 30: tồn 10, đơn mua PO5 về ngày 8 trong khi lệnh cần ngày 3.
        var items = new Dictionary<int, MrpItem> { [1] = Item(1, make: true), [2] = Item(2, onHand: 10) };
        var r = Mrp.Run(D0, D(60), "day", items, [new(1, 2, 3)],
            [Need(12, 6), Need(20, 9, 2), new(2, D(3), 30, "MO", "NVL lệnh MO7") { Doc = 7 }],
            [new(1, D(12), 10, "MO", "Lệnh MO7") { Doc = 7, Line = 7 }, Po(8, 20, 5, 2)], null, new MrpOptions { Advice = new() });
        var (tree, sales) = MrpPegging.Serves(r.Pegs, "PO", 5);
        Assert.Equal(("MO", 20m, 5), (tree[0].Kind, tree[0].Quantity, tree[0].LateDays));
        Assert.Equal(2, tree[0].Children.Count);
        Assert.Equal([(1, 6m, 5), (2, 4m, 0)], sales.Select(s => (s.OrderId, s.Quantity, s.LateDays)));
        // Đơn bán 2: 4 từ lệnh MO7, 5 từ lệnh dự kiến; lệnh dự kiến lấy thép mua dự kiến.
        var src = MrpPegging.Sources(r.Pegs, "SO", 2);
        Assert.Equal([("MO", 4m), ("PLAN", 5m)], src.Select(n => (n.Kind, n.Quantity)));
        Assert.Equal(["OH", "PO"], src[0].Children.Select(c => c.Kind));
        Assert.Equal(("PLAN", 15m), (src[1].Children.Single().Kind, src[1].Children.Single().Quantity));
    }

    [Fact]
    public void Unassigned_receipt_and_missing_source_are_visible()
    {
        var r = Run(Item(1), [], [Po(5, 10)]);
        Assert.Equal("FREE", Assert.Single(MrpPegging.Serves(r.Pegs, "PO", 10).Tree).Kind);
        var items = new Dictionary<int, MrpItem> { [1] = Item(1) };
        r = Mrp.Run(D0, D(5), "day", items, [], [Need(3, 10)], [], null, new MrpOptions { Closed = new Dictionary<int, List<(DateTime, DateTime)>> { [1] = [(D0, D(30))] } });
        Assert.Equal("NONE", Assert.Single(MrpPegging.Sources(r.Pegs, "SO", 1)).Kind);
    }
}
