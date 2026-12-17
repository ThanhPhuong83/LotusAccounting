using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

/// <summary>Nhận gia công cho khách (271): quyết toán vật tư, dở dang của sản phẩm chưa giao.</summary>
public class TollTests
{
    [Fact]
    public void Settlement_follows_the_worked_example()
    {
        // Nhận 1.050 m; 500 áo × 2 m, hao hụt 3% = 1.030 m; dùng 1.040, trả 10.
        var b = Assert.Single(TollRules.Settle([new(1, 7, 2, 3)], new Dictionary<int, decimal> { [1] = 500 }, [new(7, 1050, 1040, 0, 10, 0, 0)]));
        Assert.Equal((1000m, 1030m, 10m, 0m, 0m), (b.Norm, b.Allowed, b.Over, b.Saved, b.Use.Remaining));
    }

    [Fact]
    public void Lost_material_counts_as_spent_and_returns_do_not()
    {
        var r = TollRules.Settle([new(1, 7, 1, 0), new(2, 7, 0.5m, 10)], new Dictionary<int, decimal> { [1] = 100, [2] = 100 }, [new(7, 200, 140, 20, 30, 5, 5)]);
        var b = Assert.Single(r);
        Assert.Equal((150m, 155m, 5m, 0m), (b.Norm, b.Allowed, b.Over, b.Use.Remaining));
    }

    [Fact]
    public void Material_not_received_yet_still_shows_its_norm()
    {
        var b = Assert.Single(TollRules.Settle([new(1, 7, 2, 0)], new Dictionary<int, decimal> { [1] = 10 }, []));
        Assert.Equal((20m, 0m, 20m, 0m), (b.Allowed, b.Over, b.Saved, b.Use.Remaining));
    }

    [Theory]
    [InlineData(1000000, 400, 100, 200000)]
    [InlineData(1000000, 0, 0, 1000000)]
    [InlineData(1000000, 500, 0, 0)]
    [InlineData(1000000, 0, 30, 1000000)]
    public void Work_in_progress_keeps_the_undelivered_share(decimal total, decimal delivered, decimal waiting, decimal expected)
        => Assert.Equal(expected, TollRules.WipForUndelivered(total, delivered, waiting));
}
