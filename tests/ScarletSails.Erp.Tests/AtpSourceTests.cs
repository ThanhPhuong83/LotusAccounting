using ScarletSails.Erp.Api.Domain;
using Xunit;

namespace ScarletSails.Erp.Tests;

/// <summary>Nguồn hàng khác cho dòng đơn bán thiếu ở kho xuất (288).</summary>
public class AtpSourceTests
{
    private static readonly DateTime Today = new(2026, 12, 17);

    [Fact]
    public void Ship_date_back_from_due()
    {
        Assert.Equal(new DateTime(2026, 12, 27), AtpSources.ShipDate(new DateTime(2026, 12, 30), 3, Today));
        Assert.Equal(Today, AtpSources.ShipDate(new DateTime(2026, 12, 18), 3, Today));   // không kịp: gửi ngay hôm nay
        Assert.Equal(new DateTime(2026, 12, 30), AtpSources.ShipDate(new DateTime(2026, 12, 30), 0, Today));
    }

    private static AtpSource S(string code, bool same, int? days, decimal avail, DateTime? earliest, DateTime due, decimal need = 10)
    {
        var ship = AtpSources.ShipDate(due, days ?? 0, Today);
        return new AtpSource(code.GetHashCode(), code, code, null, null, same, days, ship, ship.AddDays(days ?? 0), avail, earliest, need) { DueDate = due };
    }

    [Fact]
    public void Full_on_time_first()
    {
        var due = new DateTime(2026, 12, 30);
        var late = S("K-XA", false, 20, 10, Today, due);              // đủ hàng nhưng 20 ngày đường: về 06/01 → trễ
        var part = S("K-GAN", true, 0, 4, null, due);                 // cùng nhà máy nhưng chỉ dư 4
        var ok = S("K-NM2", false, 3, 10, new DateTime(2026, 12, 27), due);
        var r = AtpSources.Rank([late, part, ok]);
        Assert.Equal(["K-NM2", "K-GAN", "K-XA"], r.Select(x => x.WarehouseCode));   // về kịp 4 trước về trễ 10
        Assert.True(ok.FullOnTime);
        Assert.False(late.FullOnTime);
        Assert.Equal(new DateTime(2026, 12, 30), ok.EarliestArrive);
    }

    [Fact]
    public void Same_plant_wins_a_tie()
    {
        var due = new DateTime(2026, 12, 30);
        var r = AtpSources.Rank([S("B", false, 2, 10, Today, due), S("A", true, 0, 10, Today, due)]);
        Assert.Equal("A", r[0].WarehouseCode);
    }
    [Fact]
    public void Spread_fills_need_in_rank_order_skipping_late()
    {
        var due = new DateTime(2026, 12, 30);
        var a = S("K-A", true, 0, 6, null, due);
        var late = S("K-XA", false, 20, 50, Today, due);              // về sau hạn giao: không gợi ý
        var b = S("K-B", false, 2, 10, null, due);
        var c = S("K-C", true, 0, 5, null, due);
        var s = AtpSources.Spread([a, late, b, c], 10);
        Assert.Equal(6, s[a.WarehouseId]);
        Assert.Equal(4, s[b.WarehouseId]);
        Assert.False(s.ContainsKey(late.WarehouseId));
        Assert.False(s.ContainsKey(c.WarehouseId));                    // đã đủ
        Assert.Empty(AtpSources.Spread([late], 10));
    }
}
