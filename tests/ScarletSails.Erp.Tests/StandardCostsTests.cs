using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

public class StandardCostsTests
{
    [Fact]
    public void Effective_picks_latest_not_after_date()
    {
        var all = new[]
        {
            new StandardCost(1, new DateTime(2026, 1, 1), 60, 20, 0, 20),
            new StandardCost(1, new DateTime(2026, 3, 1), 70, 25, 0, 25),
            new StandardCost(2, new DateTime(2026, 6, 1), 50, 0, 0, 0),
        };
        var feb = StandardCosts.Effective(all, new DateTime(2026, 2, 28));
        Assert.Equal(100, feb[1].Total);
        Assert.False(feb.ContainsKey(2));
        Assert.Equal(120, StandardCosts.Effective(all, new DateTime(2026, 3, 1))[1].Total);
    }

    [Fact]
    public void Variance_against_norm()
    {
        Assert.Equal((1_000_000m, -66_667m, -6.7m), StandardCosts.Variance(10, 933_333, 100_000));
        Assert.Equal((150m, 50m, 33.3m), StandardCosts.Variance(1.5m, 200, 100));
        Assert.Equal((0m, 0m, (decimal?)null), StandardCosts.Variance(10, 500, null));
        Assert.Equal((0m, 0m, (decimal?)null), StandardCosts.Variance(10, 500, 0));
    }
}
