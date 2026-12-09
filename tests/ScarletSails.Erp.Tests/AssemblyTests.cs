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

    [Fact]
    public void Extra_costs_are_checked()
    {
        Assert.Null(Assembly.CostProblem([("334", 2_000_000m), ("331", 500_000m)]));
        Assert.Null(Assembly.CostProblem([]));
        Assert.Contains("chưa chọn TK đối ứng", Assembly.CostProblem([(null, 1_000m)]));
        Assert.Contains("vật tư phụ có quản lý kho", Assembly.CostProblem([("1521", 1_000m)]));
        Assert.Contains("vật tư phụ có quản lý kho", Assembly.CostProblem([("154", 1_000m)]));
        Assert.Contains("lớn hơn 0", Assembly.CostProblem([("334", 0m)]));
        Assert.Contains("không có số lẻ", Assembly.CostProblem([("334", 1_000.5m)]));
        Assert.Contains("Tối đa 20", Assembly.CostProblem(Enumerable.Range(0, 21).Select(_ => ((string?)"334", 1m)).ToList()));
        // Giá trị nhập = xuất + chi phí thêm, chia đơn giá vẫn khớp đồng.
        var (price, exact) = Assembly.PriceFor(10_000_000 + 2_500_000, 3);
        Assert.True(exact);
        Assert.Equal(12_500_000m, decimal.Round(price * 3, 0, MidpointRounding.AwayFromZero));
    }

    [Fact]
    public void Lots_are_taken_first_in_first_out()
    {
        (string, decimal)[] lots = [("L1", 3), ("L2", 0), ("L3", 5), ("L4", 10)];
        var (parts, shortage) = Assembly.AllocateLots(7, lots);
        Assert.Equal([("L1", 3m), ("L3", 4m)], parts);
        Assert.Equal(0m, shortage);
        (parts, shortage) = Assembly.AllocateLots(2.5m, lots);
        Assert.Equal([("L1", 2.5m)], parts);
        (parts, shortage) = Assembly.AllocateLots(20, lots);
        Assert.Equal(18m, parts.Sum(p => p.Quantity));
        Assert.Equal(2m, shortage);
        (parts, shortage) = Assembly.AllocateLots(1, Array.Empty<(string, decimal)>());
        Assert.Empty(parts);
        Assert.Equal(1m, shortage);
    }
}
