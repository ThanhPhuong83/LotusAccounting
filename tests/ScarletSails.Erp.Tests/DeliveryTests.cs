using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

/// <summary>Phiếu giao hàng tách hoá đơn (141): giá vốn hoá đơn lấy từ giá trị còn lại của phiếu giao.</summary>
public class DeliveryTests
{
    [Fact]
    public void Partial_invoices_share_cost_and_last_takes_rest()
    {
        // Giao 3 cái giá trị 100.000 (không chia hết): 1 + 1 + 1 → 33.333 + 33.334 (còn 66.667 / 2) + 33.333; tổng đúng 100.000.
        var c1 = TradeRules.DeliveryCost(3, 100_000, 1);
        var c2 = TradeRules.DeliveryCost(2, 100_000 - c1, 1);
        var c3 = TradeRules.DeliveryCost(1, 100_000 - c1 - c2, 1);
        Assert.Equal(33_333m, c1);
        Assert.Equal(33_334m, c2);
        Assert.Equal(100_000m, c1 + c2 + c3);
    }

    [Fact]
    public void Whole_or_over_remaining_takes_all_and_empty_gives_zero()
    {
        Assert.Equal(172_500m, TradeRules.DeliveryCost(15, 172_500, 15));
        Assert.Equal(250_000m, TradeRules.DeliveryCost(40, 400_000, 25));
        Assert.Equal(0m, TradeRules.DeliveryCost(0, 0, 5));
    }
}
