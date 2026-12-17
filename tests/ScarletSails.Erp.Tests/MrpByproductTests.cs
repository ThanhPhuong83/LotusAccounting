using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

/// <summary>Hoạch định tính phụ phẩm thu hồi là nguồn; lệnh sản xuất theo lịch công đoạn.</summary>
public class MrpByproductTests
{
    private static readonly DateTime D0 = new(2026, 12, 14);
    private static DateTime D(int n) => D0.AddDays(n);
    private static MrpItem Item(int id, bool make = false, int lead = 0, decimal onHand = 0) => new(id, $"I{id}", onHand, 0, lead, 0, 0, make);
    private static MrpFlow Need(int item, int day, decimal q, int doc = 1) => new(item, D(day), q, "SO", $"Đơn bán SO{doc}") { Doc = doc, Line = doc };
    private static MrpResult Run(MrpItem[] items, MrpBom[] bom, MrpByproduct[] by, MrpFlow[] needs, MrpFlow[]? supplies = null, MrpAdviceRule? advice = null)
        => Mrp.Run(D0, D(60), "day", items.ToDictionary(i => i.ItemId), bom, needs, supplies ?? [], null, new MrpOptions { Byproducts = by, Advice = advice });
    private static decimal Planned(MrpResult r, int item) => r.Orders.Where(o => o.ItemId == item).Sum(o => o.Quantity);

    [Fact]
    public void Byproduct_of_a_planned_order_reduces_later_purchases()
    {
        // 1 bàn thu 0,5 kg vụn; vụn bán ngày 20, bàn xong ngày 10.
        var r = Run([Item(1, true, 2), Item(2)], [], [new(1, 2, 0.5m)], [Need(1, 10, 100), Need(2, 20, 80, 2)]);
        Assert.Equal(30, Planned(r, 2));
        var peg = r.Pegs.Single(p => p.FromKind == "BYP");
        Assert.Equal((50m, D(10), 1), (peg.Quantity, peg.FromDate, peg.FromDoc));
    }

    [Fact]
    public void Byproduct_comes_too_late_for_an_earlier_need()
    {
        var r = Run([Item(1, true, 2), Item(2)], [], [new(1, 2, 1)], [Need(1, 10, 100), Need(2, 5, 40, 2)]);
        Assert.Equal((40m, D(5)), (Planned(r, 2), r.Orders.Single(o => o.ItemId == 2).NeedDate));
    }

    [Fact]
    public void Reused_in_the_same_product_covers_the_next_order_not_its_own()
    {
        // Nhựa tái sinh: mỗi sản phẩm dùng 0,2 và trả lại 0,2.
        var r = Run([Item(1, true, 2), Item(2)], [new(1, 2, 0.2m)], [new(1, 2, 0.2m)], [Need(1, 10, 100), Need(1, 30, 100, 2)]);
        Assert.Equal(20, Planned(r, 2));
    }

    [Fact]
    public void Byproduct_that_makes_its_own_parent_is_left_out_instead_of_failing()
    {
        // 3 làm từ 1; làm 1 thu được 3.
        var r = Run([Item(1, true), Item(3, true)], [new(3, 1, 1)], [new(1, 3, 1)], [Need(3, 10, 5)]);
        Assert.Equal((5m, 5m), (Planned(r, 3), Planned(r, 1)));
        Assert.DoesNotContain(r.Pegs, p => p.FromKind == "BYP");
    }

    [Fact]
    public void Byproduct_norm_outside_its_dates_is_ignored()
        => Assert.Equal(80, Planned(Run([Item(1, true, 2), Item(2)], [], [new(1, 2, 0.5m, D(40))], [Need(1, 10, 100), Need(2, 20, 80, 2)]), 2));

    private static MrpFlow Mo(int finish, int due, decimal q = 10) => new(1, D(finish), q, "MO", "Lệnh sản xuất L1") { Doc = 7, Line = 70, Due = D(due) };

    [Fact]
    public void Late_schedule_does_not_create_a_second_order()
    {
        var r = Run([Item(1, true)], [], [], [Need(1, 12, 10)], [Mo(14, 12)]);
        Assert.Empty(r.Orders);
        Assert.Equal((D(12), D(14)), (r.Slips.Single().Need, r.Slips.Single().Finish));
        Assert.Equal(2, Assert.Single(MrpPegging.Serves(r.Pegs, "MO", 7).Sales).LateDays);
        Assert.Equal(0, r.Items.Single().Ending);
    }

    [Fact]
    public void Schedule_past_the_horizon_still_serves_its_need()
    {
        var r = Run([Item(1, true)], [], [], [Need(1, 59, 10)], [Mo(70, 59)]);
        Assert.Empty(r.Orders);
        Assert.Single(r.Slips);
    }

    [Fact]
    public void Order_promised_after_the_need_still_gets_a_proposal()
        => Assert.Equal(10, Planned(Run([Item(1, true)], [], [], [Need(1, 5, 10)], [Mo(14, 12)]), 1));

    [Fact]
    public void Advice_compares_the_date_written_on_the_order()
    {
        // Lịch xong sớm (ngày 3), lệnh ghi ngày 12, cần ngày 12: không nhắc dời.
        Assert.Empty(Run([Item(1, true)], [], [], [Need(1, 12, 10)], [Mo(3, 12)], new()).Advices);
        var a = Assert.Single(Run([Item(1, true)], [], [], [Need(1, 8, 10)], [Mo(14, 12)], new()).Advices);
        Assert.Equal(("in", D(12), (DateTime?)D(8)), (a.Action, a.OldDate, a.NewDate));
    }

    [Fact]
    public void Tracing_stops_when_a_byproduct_feeds_its_own_order()
    {
        MrpPeg[] pegs = [new(2, 5, "BY", 7, "Phụ phẩm L1", D(1), "MO", 7, null, "NVL L1", D(2)), new(1, 10, "MO", 7, "L1", D(5), "SO", 1, 1, "SO1", D(4))];
        Assert.Single(MrpPegging.Serves(pegs, "MO", 7).Sales);
        Assert.Empty(Assert.Single(MrpPegging.Sources(pegs, "MO", 7)).Children);
    }
}
