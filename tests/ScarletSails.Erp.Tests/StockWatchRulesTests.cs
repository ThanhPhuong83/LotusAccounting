using static ScarletSails.Erp.Api.Domain.StockWatchRules;

namespace ScarletSails.Erp.Tests;

/// <summary>Agent Tồn kho: tốc độ xuất, số ngày đủ dùng, số lượng đặt, mức gấp.</summary>
public class StockWatchRulesTests
{
    [Theory]
    [InlineData(90, 365, 1.0)]        // 90 đơn vị trong 90 ngày
    [InlineData(90, 45, 2.0)]         // mới có số liệu 45 ngày
    [InlineData(90, 20, null)]        // chưa đủ 30 ngày
    [InlineData(0, 365, null)]
    public void Daily_use(int issued, int history, double? expected) => Assert.Equal((decimal?)expected, PerDay(issued, history));

    [Fact]
    public void Days_of_cover()
    {
        Assert.Equal(3, Cover(7, 2));
        Assert.Equal(0, Cover(-5, 2));
        Assert.Null(Cover(7, null));
    }

    [Theory]
    [InlineData(6, 0, 20, 50, 0, 0, 44)]       // bù lên tối đa
    [InlineData(6, 0, 20, 0, 0, 0, 14)]        // không khai tối đa: bù lên tối thiểu
    [InlineData(6, 14, 20, 50, 0, 0, 0)]       // đơn nháp, đề nghị mua đã đủ mức tối thiểu
    [InlineData(6, 10, 20, 50, 0, 0, 34)]
    [InlineData(6, 0, 20, 50, 60, 0, 60)]      // số lượng đặt tối thiểu
    [InlineData(6, 0, 20, 50, 0, 12, 48)]      // bội số đặt
    [InlineData(20, 0, 20, 50, 0, 0, 0)]       // đúng mức tối thiểu: chưa đặt
    [InlineData(-5, 0, 20, 50, 0, 0, 55)]
    public void Order_quantity(int available, int pending, int min, int max, int moq, int multiple, int expected) => Assert.Equal(expected, OrderQty(available, pending, min, max, moq, multiple));

    [Fact]
    public void Urgent_when_out_of_stock_oversold_or_shorter_than_lead_time()
    {
        Assert.Equal("high", Level(0, 5, null, 0));
        Assert.Equal("high", Level(10, -1, null, 0));
        Assert.Equal("high", Level(10, 10, 4, 5));
        Assert.Equal("warn", Level(10, 10, 5, 5));
        Assert.Equal("warn", Level(10, 10, null, 5));
    }
}
