using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

/// <summary>Khả năng đáp ứng đơn bán (156): số hứa giao được theo ngày, ngày sớm nhất đủ hàng, phân bổ cho đơn bán.</summary>
public class AtpTests
{
    private static readonly DateTime D0 = new(2026, 3, 1);
    private static DateTime D(int day) => new(2026, 3, day);
    private static AtpFlow In(int day, decimal q, string src = "PO") => new(D(day), q, true, "PO", src);
    private static AtpFlow Out(int day, decimal q, long? r = null, long prio = 0) => new(D(day), q, false, "SO", $"SO{r}", r, prio);

    [Fact]
    public void Available_does_not_take_goods_committed_later()
    {
        // Tồn 10; ngày 10 giao 8 cho đơn đã có → ngày 5 chỉ hứa thêm được 2 dù đang có 10.
        var flows = new[] { Out(10, 8, 1) };
        var c = Atp.Check(10, D0, flows, D(5), 5);
        Assert.Equal(2m, c.Available);
        Assert.False(c.Ok(5));
        Assert.Null(c.EarliestDate);
        // Hàng về ngày 15 → đủ từ ngày 15.
        c = Atp.Check(10, D0, flows.Append(In(15, 6)), D(5), 5);
        Assert.Equal(2m, c.Available);
        Assert.Equal(D(15), c.EarliestDate);
        Assert.True(Atp.Check(10, D0, flows.Append(In(15, 6)), D(20), 8).Ok(8));
    }

    [Fact]
    public void Past_dates_count_as_today_and_negative_stock_gives_zero()
    {
        var c = Atp.Check(-3, D0, [new AtpFlow(D0.AddDays(-5), 2, true, "PO", "PO cũ")], D0.AddDays(-10), 1);
        Assert.Equal(D0, c.Date);
        Assert.Equal(0m, c.Available);
        Assert.Null(c.EarliestDate);
        Assert.Equal(3m, Atp.Check(5, D0, [Out(3, 1), In(4, 2), Out(6, 3)], D(1), 1).Available);
    }

    [Fact]
    public void Timeline_has_running_balance_and_available()
    {
        var t = Atp.Timeline(5, D0, [Out(8, 7, 2), In(4, 10), Out(4, 3, 1)]);
        Assert.Equal(["PO", "SO", "SO"], t.Select(p => p.Kind));
        Assert.Equal([15m, 12m, 5m], t.Select(p => p.Balance));
        Assert.Equal([5m, 5m, 5m], t.Select(p => p.Available));
    }

    [Fact]
    public void Allocation_first_come_first_served_with_backlog()
    {
        // Tồn 4. Ngày 5: A cần 6 (giao 4, nợ 2), ngày 6: B cần 3 (0, nợ 3). Ngày 9 về 4 → A đủ ngày 9, B nhận 2. Ngày 12 về 5 → B đủ ngày 12.
        var a = Atp.Allocate(4, D0, [Out(5, 6, 1), Out(6, 3, 2), In(9, 4), In(12, 5)]).ToDictionary(x => x.Ref);
        Assert.Equal(4m, a[1].OnTime);
        Assert.Equal(D(9), a[1].FullDate);
        Assert.Equal(0m, a[2].OnTime);
        Assert.Equal(3m, a[2].Short);
        Assert.Equal(D(12), a[2].FullDate);
    }

    [Fact]
    public void Allocation_same_day_by_priority_and_firm_demand_first()
    {
        // Cùng ngày: nhu cầu không phải đơn bán (Priority 0) trước, rồi đơn đặt sớm hơn.
        var flows = new[] { Out(5, 4, 2, prio: 200), Out(5, 4, 1, prio: 100), new AtpFlow(D(5), 3, false, "MO", "NVL lệnh SX") };
        var a = Atp.Allocate(8, D0, flows).ToDictionary(x => x.Ref);
        Assert.Equal(2, a.Count);
        Assert.Equal(4m, a[1].OnTime);
        Assert.Equal(1m, a[2].OnTime);
        Assert.Null(a[2].FullDate);
    }

    [Fact]
    public void Receipt_same_day_comes_before_issue()
    {
        var c = Atp.Check(0, D0, [In(10, 5)], D(10), 5);
        Assert.True(c.Ok(5));
        var a = Atp.Allocate(0, D0, [Out(10, 5, 1), In(10, 5)]);
        Assert.Equal(5m, a[0].OnTime);
        Assert.Equal(D(10), a[0].FullDate);
    }
}
