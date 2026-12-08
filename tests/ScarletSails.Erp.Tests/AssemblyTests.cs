using ScarletSails.Erp.Api.Domain;
using Xunit;

namespace ScarletSails.Erp.Tests;

public class AssemblyTests
{
    [Fact]
    public void Bom_is_scaled_with_loss_rate()
    {
        var lines = Assembly.Scale([new(10, 2, 0), new(11, 0.5m, 10), new(12, 1.333m, 0)], 3);
        Assert.Equal([(10, 6m), (11, 1.65m), (12, 3.999m)], lines);
    }

    [Fact]
    public void Allocation_keeps_the_total_and_puts_rounding_on_the_biggest_weight()
    {
        var parts = Assembly.Allocate(1_000_000, [1, 1, 1]);
        Assert.Equal(1_000_000m, parts.Sum());
        Assert.Equal([333_334m, 333_333m, 333_333m], parts);
        Assert.Equal([250_000m, 750_000m], Assembly.Allocate(1_000_000, [100, 300]));
        Assert.Equal([500m, 500m], Assembly.Allocate(1_000, [0, 0])); // chưa có giá → chia đều
    }

    [Theory]
    [InlineData(1_000_001, 3)]
    [InlineData(10_000_000, 7)]
    [InlineData(123_457, 0.5)]
    [InlineData(999_999, 11)]
    public void Price_gives_back_the_exact_amount(decimal amount, decimal quantity)
    {
        var (price, exact) = Assembly.PriceFor(amount, quantity);
        Assert.True(exact);
        Assert.Equal(amount, decimal.Round(quantity * price, 0, MidpointRounding.AwayFromZero));
        Assert.Equal(price, decimal.Round(price, 2));
    }

    [Fact]
    public void Order_problems()
    {
        Assert.Null(Assembly.Problem(1, 2, [(2, 1m)]));
        Assert.Contains("lớn hơn 0", Assembly.Problem(1, 0, [(2, 1m)]));
        Assert.Contains("định mức", Assembly.Problem(1, 2, []));
        Assert.Contains("trùng với hàng lắp ráp", Assembly.Problem(1, 2, [(1, 1m)]));
        Assert.Contains("3 số lẻ", Assembly.Problem(1, 2, [(2, 1.0001m)]));
    }
}
