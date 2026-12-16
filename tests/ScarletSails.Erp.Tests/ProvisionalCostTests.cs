using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

/// <summary>Giá tạm tính nhập kho thành phẩm khi báo hoàn thành (242); kiểm tra khoá sổ khi còn giá tạm tính.</summary>
public class ProvisionalCostTests
{
    [Theory]
    [InlineData("standard", 100.0, 90.0, 100.0)]
    [InlineData("standard", null, 90.0, 90.0)]
    [InlineData("standard", 0.0, 90.0, 90.0)]
    [InlineData("last", 100.0, 90.0, 90.0)]
    [InlineData("last", 100.0, null, 100.0)]
    [InlineData("last", null, null, null)]
    public void Picks_source_by_setting(string mode, double? standard, double? last, double? expected)
        => Assert.Equal((decimal?)expected, ProductionOrders.ProvisionalCost(mode, (decimal?)standard, (decimal?)last, "giá thành tháng 01/2026").Cost);

    [Fact]
    public void Rounds_to_two_decimals_and_names_source()
    {
        Assert.Equal((33.33m, "giá thành tháng 01/2026"), ProductionOrders.ProvisionalCost("last", null, 100m / 3, "giá thành tháng 01/2026"));
        Assert.Equal((null, null), ProductionOrders.ProvisionalCost("last", null, 0.001m, "x"));
    }

    [Fact]
    public void Close_check_blocks_month_with_provisional_receipts()
    {
        var facts = new CloseCheckFacts
        {
            Year = 2026, Month = 3, ProvisionalReceipts = 2, ProvisionalAmount = 1_000_000,
            Jobs = [new PeriodJobState("costing", "GT", "Tính giá thành sản phẩm", null, false, false, null, null)],
        };
        var item = Assert.Single(CloseCheckRules.Evaluate(facts), i => i.Key == "job-costing");
        Assert.Equal("high", item.Severity);
        Assert.Equal(2, item.Count);
    }
}
