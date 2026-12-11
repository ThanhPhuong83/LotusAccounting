using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

public class ProductionOrderTests
{
    [Fact]
    public void Norm_includes_loss() => Assert.Equal(2.1m, ProductionOrders.PerUnit(2, 5));

    [Fact]
    public void Materials_norm_issued_remaining_over()
    {
        OrderLineQty[] lines = [new(1, 10, 100, 60), new(2, 11, 50, 50)];
        OrderNorm[] norms = [new(1, 20, 2.1m), new(1, 21, 1), new(2, 20, 1)];
        var m = ProductionOrders.Materials(lines, norms, new Dictionary<int, decimal> { [20] = 190, [21] = 100, [22] = 3 }).ToDictionary(x => x.MaterialId);
        Assert.Equal(new OrderMaterial(20, 260, 176, 190, 70, 14), m[20]);
        Assert.Equal(new OrderMaterial(21, 100, 60, 100, 0, 40), m[21]);
        Assert.Equal(new OrderMaterial(22, 0, 0, 3, 0, 3), m[22]);   // xuất ngoài định mức
    }

    [Fact]
    public void Percent_caps_each_line()
    {
        Assert.Equal(73.3m, ProductionOrders.Percent([new(1, 10, 100, 60), new(2, 11, 50, 50)]));
        Assert.Equal(50m, ProductionOrders.Percent([new(1, 10, 100, 100), new(2, 11, 100, 0)]));
        Assert.Equal(0m, ProductionOrders.Percent([]));
    }

    [Fact]
    public void Next_code_per_month()
    {
        Assert.Equal("LSX2603-001", ProductionOrders.NextCode(new DateTime(2026, 3, 1), []));
        Assert.Equal("LSX2603-003", ProductionOrders.NextCode(new DateTime(2026, 3, 9), ["LSX2603-002", "LSX2602-009", "X"]));
    }
}
