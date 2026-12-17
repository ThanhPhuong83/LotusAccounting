using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Features;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Tests;

/// <summary>Nhiều nhà máy (270): điều chuyển trong hoạch định, khoá mặt hàng × nhà máy, chi phí chung phân bổ trong nhà máy.</summary>
public class PlantTests
{
    private static readonly DateTime D0 = new(2026, 12, 14);
    private static DateTime D(int n) => D0.AddDays(n);

    [Fact]
    public void Transfer_creates_a_need_at_the_supplying_plant()
    {
        // 1 = ghế ở nhà máy B, lấy từ 2 = ghế ở nhà máy A (làm 3 ngày, đi đường 2 ngày); 3 = thép ở A.
        var items = new Dictionary<int, MrpItem>
        {
            [1] = new(1, "GHE (B)", 5, 0, 2, 0, 0, true) { TransferFrom = "A" }, [2] = new(2, "GHE (A)", 10, 0, 3, 0, 0, true), [3] = new(3, "THEP (A)", 0, 0, 1, 0, 0, false),
        };
        var r = Mrp.Run(D0, D(60), "day", items, [new(1, 2, 1), new(2, 3, 4)], [new(1, D(20), 45, "SO", "DB01") { Doc = 1 }], []);
        Assert.Equal([(1, 40m, D(18), D(20)), (2, 30m, D(15), D(18)), (3, 120m, D(14), D(15))], r.Orders.Select(o => (o.ItemId, o.Quantity, o.ReleaseDate, o.NeedDate)));
        Assert.Contains(r.Items[0].Lines, l => l.Source == "Điều chuyển dự kiến từ A");
        Assert.Contains(r.Items[1].Lines, l => l.Source.StartsWith("Điều chuyển dự kiến đi GHE (B)"));
    }

    [Fact]
    public void Keys_keep_plants_apart_and_map_back()
    {
        var k = new PlantStore.Keys(true);
        Assert.NotEqual(k.Of(7, 1), k.Of(7, 2));
        Assert.Equal(k.Of(7, 1), k.Of(7, 1));
        Assert.Equal((7, (int?)2), k.Back(k.Of(7, 2)));
        var one = new PlantStore.Keys(false);
        Assert.Equal((7, (int?)null), one.Back(one.Of(7, 2)));
    }

    private static List<CostPoolResult> Pools(IReadOnlyDictionary<int, HashSet<int>>? scope)
        => PeriodEndRules.CostPools([new("621", 1, 100), new("621", 2, 300), new("621", 3, 100), new("627", 90, 80), new("627", null, 50)], [],
            [new(1, "manual", 0, 0, 1), new(2, "manual", 0, 0, 1), new(3, "manual", 0, 0, 1)], true, "621", scope: scope);

    [Fact]
    public void Plant_overhead_stays_inside_the_plant()
    {
        // Vụ việc 1, 2 thuộc nhà máy có vụ việc chung 90; vụ việc 3 thuộc nhà máy khác. 50 không ghi vụ việc là chi phí chung cả đơn vị.
        var r = Pools(new Dictionary<int, HashSet<int>> { [90] = [90, 1, 2] });
        Assert.Equal([20m + 10m, 60m + 30m, 10m], r.Select(p => p.Shared));
        Assert.Equal([26m, 78m, 26m], Pools(null).Select(p => p.Shared));
    }

    [Fact]
    public void Plant_overhead_without_a_basis_names_the_plant()
        => Assert.Contains("nhà máy", Assert.Throws<ErpException>(() => PeriodEndRules.CostPools([new("621", 1, 100), new("627", 91, 80), new("622", 2, 5)], [],
            [new(1, "manual", 0, 0, 1), new(2, "manual", 0, 0, 1)], true, "621", scope: new Dictionary<int, HashSet<int>> { [91] = [91, 2] })).Message);

    [Fact]
    public void Shop_overhead_goes_by_hours_at_the_shop()
    {
        // Phân xưởng (287): vụ việc 70 là chi phí chung của phân xưởng hàn; vụ việc 1 có 6 giờ máy, 2 giờ công tại phân xưởng, vụ việc 2 có 2 giờ máy, 6 giờ công,
        // vụ việc 3 không qua phân xưởng. 627 theo giờ máy, 622 theo giờ công; 50 không vụ việc vẫn theo căn cứ chung (621).
        var shops = new Dictionary<int, IReadOnlyDictionary<int, (decimal Labor, decimal Machine)>> { [70] = new Dictionary<int, (decimal, decimal)> { [1] = (2, 6), [2] = (6, 2) } };
        var r = PeriodEndRules.CostPools([new("621", 1, 100), new("621", 2, 300), new("621", 3, 100), new("627", 70, 80), new("622", 70, 40), new("627", null, 50)], [],
            [new(1, "manual", 0, 0, 1), new(2, "manual", 0, 0, 1), new(3, "manual", 0, 0, 1)], true, "621", shops: shops);
        Assert.Equal([60m + 10m + 10m, 20m + 30m + 30m, 10m], r.Select(p => p.Shared));
        Assert.Contains(r[0].Lines, l => l.Credit == "627" && l.Amount == 60m && l.CreditJobId == 70);
    }

    [Fact]
    public void Shop_overhead_without_hours_is_an_error()
    {
        var shops = new Dictionary<int, IReadOnlyDictionary<int, (decimal Labor, decimal Machine)>> { [70] = new Dictionary<int, (decimal, decimal)> { [1] = (2, 0) } };
        var ex = Assert.Throws<ErpException>(() => PeriodEndRules.CostPools([new("621", 1, 100), new("627", 70, 80)], [], [new(1, "manual", 0, 0, 1)], true, "621", shops: shops));
        Assert.Contains("phân xưởng", ex.Message);
        Assert.Contains("giờ máy", ex.Message);
    }
}
