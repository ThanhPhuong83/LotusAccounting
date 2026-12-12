using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Tests;

/// <summary>Hoạch định nhu cầu vật tư (147): lô đặt, cấp định mức, trừ dự báo, tính nhu cầu thuần nhiều cấp.</summary>
public class MrpTests
{
    private static readonly DateTime D0 = new(2026, 12, 14);   // thứ Hai

    private static MrpItem Item(int id, string code, decimal onHand = 0, decimal safety = 0, int lead = 0, decimal min = 0, decimal mult = 0, bool make = false)
        => new(id, code, onHand, safety, lead, min, mult, make);

    [Fact]
    public void Lot_size_respects_minimum_and_multiple()
    {
        Assert.Equal(7m, Mrp.LotSize(7, 0, 0));
        Assert.Equal(50m, Mrp.LotSize(7, 50, 0));
        Assert.Equal(60m, Mrp.LotSize(51, 50, 12));
        Assert.Equal(0.5m, Mrp.LotSize(0.5m, 0, 0));
        Assert.Equal(1.235m, Mrp.LotSize(1.2341m, 0, 0));   // làm tròn lên 3 số lẻ
    }

    [Fact]
    public void Bucket_maps_to_period_start_not_before_run_date()
    {
        Assert.Equal(D0, Mrp.Bucket(D0.AddDays(-5), D0, "day"));
        Assert.Equal(D0.AddDays(7), Mrp.Bucket(D0.AddDays(10), D0, "week"));            // thứ Năm tuần sau → thứ Hai tuần sau
        Assert.Equal(D0, Mrp.Bucket(new DateTime(2026, 12, 20), D0, "month"));          // tháng hiện tại → ngày tính
        Assert.Equal(new DateTime(2027, 1, 1), Mrp.Bucket(new DateTime(2027, 1, 20), D0, "month"));
    }

    [Fact]
    public void Levels_follow_lowest_position_and_detect_cycles()
    {
        // Bàn (1) cần mặt (2) + chân (3); mặt (2) cần ván (4); chân (3) cũng cần ván (4) → ván cấp 2.
        var bom = new List<MrpBom> { new(1, 2, 1), new(1, 3, 4), new(2, 4, 1), new(3, 4, 0.25m) };
        var (lv, _) = Mrp.Levels([1, 2, 3, 4], bom);
        Assert.NotNull(lv);
        Assert.Equal(0, lv![1]);
        Assert.Equal(1, lv[2]);
        Assert.Equal(2, lv[4]);
        var (bad, cycle) = Mrp.Levels([1, 2], [new(1, 2, 1), new(2, 1, 1)]);
        Assert.Null(bad);
        Assert.Equal([1, 2], cycle);
        // 1 → 2 → 3 → 1 là vòng; 4 nằm dưới vòng (NVL của 2), 5 là thành phẩm dùng 1 — không thuộc vòng.
        (bad, cycle) = Mrp.Levels([1, 2, 3, 4, 5], [new(1, 2, 1), new(2, 3, 1), new(3, 1, 1), new(2, 4, 1), new(5, 1, 1)]);
        Assert.Null(bad);
        Assert.Equal([1, 2, 3], cycle);
    }

    [Fact]
    public void Forecast_is_consumed_by_sales_of_same_month()
    {
        var fc = new List<MrpFlow>
        {
            new(1, new DateTime(2026, 12, 15), 30, "FC", "f1"), new(1, new DateTime(2026, 12, 28), 30, "FC", "f2"),
            new(1, new DateTime(2027, 1, 10), 40, "FC", "f3"),
        };
        var so = new List<MrpFlow> { new(1, new DateTime(2026, 12, 20), 45, "SO", "s"), new(2, new DateTime(2027, 1, 5), 99, "SO", "x") };
        var r = Mrp.ConsumeForecast(fc, so);
        Assert.Equal(2, r.Count);
        Assert.Equal(15m, r[0].Quantity);              // f1 hết, f2 còn 15
        Assert.Equal(new DateTime(2026, 12, 28), r[0].Date);
        Assert.Equal(40m, r[1].Quantity);              // tháng 1 không có đơn bán mặt hàng 1
    }

    [Fact]
    public void Nets_requirements_with_receipts_and_safety_stock()
    {
        var items = new Dictionary<int, MrpItem> { [1] = Item(1, "A", onHand: 20, safety: 5, lead: 3, min: 10) };
        var demands = new List<MrpFlow> { new(1, D0.AddDays(2), 10, "SO", "ĐH1"), new(1, D0.AddDays(10), 30, "SO", "ĐH2") };
        var supplies = new List<MrpFlow> { new(1, D0.AddDays(5), 8, "PO", "MH1") };
        var r = Mrp.Run(D0, D0.AddDays(30), "day", items, [], demands, supplies);
        // 20 − 10 = 10; + 8 = 18; − 30 = −12 → cần 5 − (−12) = 17 (≥ tối thiểu 10) ngày D0+10, đặt ngày D0+7.
        var o = Assert.Single(r.Orders);
        Assert.Equal(17m, o.Quantity);
        Assert.Equal(D0.AddDays(10), o.NeedDate);
        Assert.Equal(D0.AddDays(7), o.ReleaseDate);
        Assert.False(o.Late);
        var it = Assert.Single(r.Items);
        Assert.Equal(5m, it.Ending);
        Assert.Equal(40m, it.Demand);
        Assert.Equal(8m, it.Supply);
    }

    [Fact]
    public void Past_due_demand_counts_today_and_marks_late()
    {
        var items = new Dictionary<int, MrpItem> { [1] = Item(1, "A", lead: 5) };
        var r = Mrp.Run(D0, D0.AddDays(30), "day", items, [], [new(1, D0.AddDays(-3), 4, "SO", "trễ"), new(1, D0.AddDays(60), 9, "SO", "ngoài kỳ")], []);
        var o = Assert.Single(r.Orders);
        Assert.Equal(D0, o.NeedDate);
        Assert.Equal(D0, o.ReleaseDate);
        Assert.True(o.Late);
        Assert.Equal(4m, o.Quantity);   // nhu cầu sau hết kỳ hoạch định bỏ qua
    }

    [Fact]
    public void Safety_stock_alone_triggers_order_at_start()
    {
        var items = new Dictionary<int, MrpItem> { [1] = Item(1, "A", onHand: 2, safety: 10, mult: 6) };
        var o = Assert.Single(Mrp.Run(D0, D0.AddDays(30), "day", items, [], [], []).Orders);
        Assert.Equal(12m, o.Quantity);   // thiếu 8, bội số 6 → 12
        Assert.Equal(D0, o.NeedDate);
        // Nhu cầu cùng ngày tính gộp vào một lệnh với phần bù tồn an toàn.
        var r = Mrp.Run(D0, D0.AddDays(30), "day", items, [], [new(1, D0.AddDays(-1), 5, "MO", "nvl")], []);
        Assert.Equal(18m, Assert.Single(r.Orders).Quantity);   // 2 − 5 = −3 → thiếu 13 → 18
    }

    [Fact]
    public void Planned_production_explodes_multi_level_bom()
    {
        // Bàn (1, sản xuất, 2 ngày) = 1 mặt (2, sản xuất, 1 ngày) + 4 chân (3, mua); mặt = 1,5 m² ván (4, mua, 7 ngày).
        var items = new Dictionary<int, MrpItem>
        {
            [1] = Item(1, "BAN", onHand: 2, lead: 2, make: true),
            [2] = Item(2, "MAT", onHand: 1, lead: 1, make: true),
            [3] = Item(3, "CHAN", onHand: 10, lead: 3),
            [4] = Item(4, "VAN", onHand: 0, lead: 7),
        };
        var bom = new List<MrpBom> { new(1, 2, 1), new(1, 3, 4), new(2, 4, 1.5m) };
        var r = Mrp.Run(D0, D0.AddDays(60), "day", items, bom, [new(1, D0.AddDays(20), 12, "SO", "ĐH")], []);
        var ban = r.Orders.Single(o => o.ItemId == 1);
        Assert.Equal(10m, ban.Quantity);
        Assert.Equal(D0.AddDays(18), ban.ReleaseDate);
        var mat = r.Orders.Single(o => o.ItemId == 2);
        Assert.Equal(9m, mat.Quantity);                     // cần 10 mặt, tồn 1
        Assert.Equal(D0.AddDays(18), mat.NeedDate);
        Assert.Equal(D0.AddDays(17), mat.ReleaseDate);
        var chan = r.Orders.Single(o => o.ItemId == 3);
        Assert.Equal(30m, chan.Quantity);                   // cần 40 chân, tồn 10
        Assert.Equal(D0.AddDays(15), chan.ReleaseDate);
        var van = r.Orders.Single(o => o.ItemId == 4);
        Assert.Equal(13.5m, van.Quantity);                  // 9 mặt × 1,5
        Assert.Equal(D0.AddDays(17), van.NeedDate);
        Assert.Equal(D0.AddDays(10), van.ReleaseDate);
        Assert.Equal(new[] { 0, 1, 1, 2 }, r.Items.Select(i => i.Level).ToArray());
    }

    [Fact]
    public void Weekly_bucket_groups_demands_into_one_order()
    {
        var items = new Dictionary<int, MrpItem> { [1] = Item(1, "A") };
        var demands = new List<MrpFlow> { new(1, D0.AddDays(8), 3, "SO", "a"), new(1, D0.AddDays(11), 4, "SO", "b"), new(1, D0.AddDays(15), 5, "SO", "c") };
        var r = Mrp.Run(D0, D0.AddDays(30), "week", items, [], demands, []);
        Assert.Equal(2, r.Orders.Count);
        Assert.Equal(7m, r.Orders[0].Quantity);
        Assert.Equal(D0.AddDays(7), r.Orders[0].NeedDate);
        Assert.Equal(5m, r.Orders[1].Quantity);
        Assert.Equal(D0.AddDays(14), r.Orders[1].NeedDate);
    }

    [Fact]
    public void Cycle_in_bom_is_rejected()
    {
        var items = new Dictionary<int, MrpItem> { [1] = Item(1, "X", make: true), [2] = Item(2, "Y", make: true) };
        var ex = Assert.Throws<ErpException>(() => Mrp.Run(D0, D0.AddDays(10), "day", items, [new(1, 2, 1), new(2, 1, 1)], [new(1, D0, 1, "SO", "s")], []));
        Assert.Contains("X, Y", ex.Message);
    }
}
