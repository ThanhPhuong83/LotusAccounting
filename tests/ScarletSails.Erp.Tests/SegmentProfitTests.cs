using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Tests;

/// <summary>Lãi lỗ theo mã thống kê (bộ phận / kênh / khu vực), phân bổ chi phí chung.</summary>
public class SegmentProfitTests
{
    private const int Hn = 1, Hp = 2, Hcm = 3;

    private static List<SegmentAmount> Data() =>
    [
        new(Hn, "511", 0, 100_000_000), new(Hp, "511", 0, 50_000_000), new(Hcm, "511", 0, 50_000_000), new(null, "511", 0, 10_000_000),
        new(Hn, "632", 60_000_000, 0), new(Hp, "632", 20_000_000, 0), new(Hcm, "632", 40_000_000, 0),
        new(Hn, "641", 5_000_000, 0), new(null, "641", 10_000_000, 0), new(null, "642", 30_000_000, 0),
        new(null, "635", 2_000_000, 0), new(null, "811", 1_000_000, 0),
    ];

    private static SegmentLine L(SegmentReport r, string key) => r.Lines.First(l => l.Key == key);

    [Fact]
    public void Direct_profit_by_segment_and_total_matches_income_statement()
    {
        var r = SegmentProfitRules.Build(Data(), [Hn, Hp, Hcm], "none", ["641", "642"]);
        var direct = L(r, "direct");
        Assert.Equal(35_000_000m, direct.Values[Hn]);
        Assert.Equal(30_000_000m, direct.Values[Hp]);
        Assert.Equal(10_000_000m, direct.Values[Hcm]);
        Assert.Equal(-33_000_000m, direct.Unassigned);
        Assert.Equal(42_000_000m, direct.Total);
        Assert.Equal(0m, L(r, "allocated").Total);
        Assert.Equal(42_000_000m, L(r, "profit").Total);
        Assert.Equal(40_000_000m, r.CommonPool);
    }

    [Theory]
    [InlineData("revenue", 20_000_000, 10_000_000, 10_000_000)]
    [InlineData("gross", 20_000_000, 15_000_000, 5_000_000)]
    [InlineData("cogs", 20_000_000, 6_666_667, 13_333_333)]
    [InlineData("equal", 13_333_334, 13_333_333, 13_333_333)]
    public void Common_costs_allocated_by_basis_keep_total(string basis, decimal hn, decimal hp, decimal hcm)
    {
        var r = SegmentProfitRules.Build(Data(), [Hn, Hp, Hcm], basis, ["641", "642"]);
        var a = L(r, "allocated");
        Assert.Equal([hn, hp, hcm], new[] { a.Values[Hn], a.Values[Hp], a.Values[Hcm] });
        Assert.Equal(-40_000_000m, a.Unassigned);
        Assert.Equal(0m, a.Total);
        var p = L(r, "profit");
        Assert.Equal(35_000_000m - hn, p.Values[Hn]);
        Assert.Equal(7_000_000m, p.Unassigned);
        Assert.Equal(42_000_000m, p.Total);
    }

    [Fact]
    public void Only_selected_common_groups_are_pooled()
    {
        var r = SegmentProfitRules.Build(Data(), [Hn, Hp, Hcm], "revenue", ["641"]);
        Assert.Equal(10_000_000m, r.CommonPool);
        Assert.Equal(5_000_000m, L(r, "allocated").Values[Hn]);
    }

    [Fact]
    public void No_weight_means_no_allocation_with_note()
    {
        var r = SegmentProfitRules.Build([new(null, "642", 1_000, 0), new(Hn, "641", 500, 0)], [Hn], "revenue", ["642"]);
        Assert.Equal(0m, L(r, "allocated").Values[Hn]);
        Assert.Single(r.Notes);
        Assert.Throws<ErpException>(() => SegmentProfitRules.Build([], [], "abc", []));
    }

    [Fact]
    public void Allocate_puts_rounding_on_largest_weight()
    {
        var a = SegmentProfitRules.Allocate(100, new Dictionary<int, decimal> { [1] = 1, [2] = 1, [3] = 1 });
        Assert.Equal(100m, a.Values.Sum());
        Assert.Equal(34m, a[1]);
        Assert.Empty(SegmentProfitRules.Allocate(100, new Dictionary<int, decimal> { [1] = 0 }));
    }
}
