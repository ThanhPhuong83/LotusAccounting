using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

/// <summary>Nhân công, chi phí chung cố định trên mức bình thường (273).</summary>
public class AbnormalCostTests
{
    [Fact]
    public void Idle_capacity_follows_the_worked_example()
    {
        // 100 triệu khấu hao, thuê xưởng; công suất bình thường 1.000 giờ máy, chạy 800 giờ: giá vốn nhận 20 triệu.
        Assert.Equal(20_000_000m, AbnormalCost.Idle(100_000_000, 800, 1000));
        Assert.Equal(0m, AbnormalCost.Idle(100_000_000, 1200, 1000));
        Assert.Equal(100_000_000m, AbnormalCost.Idle(100_000_000, 0, 1000));
        Assert.Equal(0m, AbnormalCost.Idle(100_000_000, 800, 0));
    }

    [Fact]
    public void Labor_over_tolerance_only()
    {
        Assert.Equal(15m, AbnormalCost.LaborExcessHours(125, 100, 10));
        Assert.Equal(0m, AbnormalCost.LaborExcessHours(108, 100, 10));
        Assert.Equal(25m, AbnormalCost.LaborExcessHours(125, 100, 0));
        Assert.Equal(7_000_000m * 15 / 125, AbnormalCost.Share(7_000_000, 15, 125));
        Assert.Equal(0m, AbnormalCost.Share(7_000_000, 15, 0));
    }

    [Fact]
    public void Standard_hours_count_setup_once()
    {
        Assert.Equal(26m, AbnormalCost.StandardLabor(3, 0.1m, 2, 100, true));
        Assert.Equal(20m, AbnormalCost.StandardLabor(3, 0.1m, 2, 100, false));
        Assert.True(AbnormalCost.IsFixed("62741", ["6274"]));
        Assert.False(AbnormalCost.IsFixed("6278", ["6274"]));
    }
}
