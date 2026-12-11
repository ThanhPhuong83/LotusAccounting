using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Features;

namespace ScarletSails.Erp.Tests;

public class CostElementsTests
{
    [Fact]
    public void Manual_wip_splits_by_open_plus_cost()
    {
        var s = CostElements.Split([0, 0, 0, 0], [10_000_000, 4_000_000, 0, 2_000_000], 0, 1_600_000, "manual");
        Assert.Equal([1_000_000m, 400_000m, 0m, 200_000m], s.Close);
        Assert.Equal([9_000_000m, 3_600_000m, 0m, 1_800_000m], s.Product);
    }

    [Fact]
    public void Material_wip_splits_by_open_plus_material_only()
    {
        // Đầu kỳ 1,0 / 0,4 / 0 / 0,2tr; NVL 6tr → dở dang 1,52tr chia theo 7 : 0,4 : 0 : 0,2.
        var open = CostElements.Opening([1_000_000, 400_000, 0, 200_000], 1_600_000);
        var s = CostElements.Split(open, [6_000_000, 3_000_000, 0, 1_000_000], 0, 1_520_000, "material");
        Assert.Equal([1_400_000m, 80_000m, 0m, 40_000m], s.Close);
        Assert.Equal(10_080_000m, s.Product.Sum());
    }

    [Fact]
    public void Opening_scales_previous_close_or_defaults_to_material()
    {
        Assert.Equal([1_500_000m, 0m, 0m, 500_000m], CostElements.Opening([300_000, 0, 0, 100_000], 2_000_000));
        Assert.Equal([700_000m, 0m, 0m, 0m], CostElements.Opening(null, 700_000));
        Assert.Equal([700_000m, 0m, 0m, 0m], CostElements.Opening([0, 0, 0, 0], 700_000));
    }

    [Fact]
    public void Transfer_in_goes_to_material_and_totals_add_up()
    {
        var s = CostElements.Split([0, 0, 0, 0], [0, 300_000, 0, 0], 1_000_001, 333_333, "manual");
        Assert.Equal(1_000_001m, s.Cost[0]);
        Assert.Equal(1_000_001m, s.TransferIn);
        Assert.Equal(333_333m, s.Close.Sum());
        Assert.Equal(1_300_001m - 333_333m, s.Product.Sum());
    }

    [Fact]
    public void Products_get_element_shares_summing_to_their_amount()
    {
        var r = CostCard.SplitProducts([1_000_001, 333_333, 0, 166_667], [500_000, 1_000_001]);
        Assert.Equal(500_000m, r[0]!.Sum());
        Assert.Equal(1_000_001m, r[1]!.Sum());
        Assert.Equal([1_000_001m, 333_333m, 0m, 166_667m], [r[0]![0] + r[1]![0], r[0]![1] + r[1]![1], 0m, r[0]![3] + r[1]![3]]);
    }

    [Theory]
    [InlineData("6271", 3)]
    [InlineData("621", 0)]
    [InlineData("6231", 2)]
    [InlineData("641", -1)]
    public void Element_of_account(string account, int index) => Assert.Equal(index, CostElements.IndexOf(account));
}
