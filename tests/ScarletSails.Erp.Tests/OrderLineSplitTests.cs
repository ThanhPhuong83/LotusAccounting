using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;
using Xunit;

namespace ScarletSails.Erp.Tests;

/// <summary>Đổi kho xuất / chia dòng đơn bán theo kho: tiền của phần chuyển và phần còn lại.</summary>
public class OrderLineSplitTests
{
    [Fact]
    public void Rate_discount_and_vat_recomputed_per_part()
    {
        // 10 × 150.000, CK 10%, VAT 8%: thành tiền 1.500.000, CK 150.000, thuế 108.000.
        var line = new OrderLineMoney(10, 150_000, 1_500_000, 10, 150_000, 8, 108_000);
        var (rest, parts) = OrderLineSplit.Split(line, [4, 1], 0);
        Assert.Equal(5, rest.Quantity);
        Assert.Equal(750_000, rest.Amount);
        Assert.Equal(75_000, rest.DiscountAmount);
        Assert.Equal(54_000, rest.VatAmount);
        Assert.Equal([4m, 1m], parts.Select(p => p.Quantity));
        Assert.Equal(600_000, parts[0].Amount);
        Assert.Equal(60_000, parts[0].DiscountAmount);
        Assert.Equal(43_200, parts[0].VatAmount);
        Assert.Equal(line.Amount, rest.Amount + parts.Sum(p => p.Amount));
        Assert.Equal(line.DiscountAmount, rest.DiscountAmount + parts.Sum(p => p.DiscountAmount));
        Assert.Equal(line.VatAmount, rest.VatAmount + parts.Sum(p => p.VatAmount));
    }

    [Fact]
    public void Amount_discount_shared_by_quantity_rest_keeps_remainder()
    {
        // CK nhập bằng tiền 100.000 trên 3 cái: phần 1 cái nhận 33.333, dòng gốc giữ 66.667 — tổng chiết khấu không đổi.
        var line = new OrderLineMoney(3, 200_000, 600_000, 0, 100_000, 10, 50_000);
        var (rest, parts) = OrderLineSplit.Split(line, [1], 0);
        Assert.Equal(33_333, parts[0].DiscountAmount);
        Assert.Equal(66_667, rest.DiscountAmount);
        Assert.Equal(16_667, parts[0].VatAmount);
        Assert.Equal(33_333, rest.VatAmount);
        Assert.Equal(100_000, rest.DiscountAmount + parts[0].DiscountAmount);
    }

    [Fact]
    public void Uom_line_splits_in_its_unit()
    {
        // 2 thùng × 24 = 48 cái, giá 480.000 / thùng.
        var line = new OrderLineMoney(48, 20_000, 960_000, 0, 0, 0, 0, 24, 2, 480_000);
        var (rest, parts) = OrderLineSplit.Split(line, [12], 0);
        Assert.Equal(0.5m, parts[0].UomQuantity);
        Assert.Equal(240_000, parts[0].Amount);
        Assert.Equal(36, rest.Quantity);
        Assert.Equal(1.5m, rest.UomQuantity);
        Assert.Equal(720_000, rest.Amount);
        // 1 cái = 1/24 thùng — không tròn 3 số lẻ.
        Assert.Throws<ErpException>(() => OrderLineSplit.Split(line, [1], 0));
    }

    [Fact]
    public void Foreign_currency_two_decimals_and_rest_must_stay()
    {
        var line = new OrderLineMoney(7, 12.35m, 86.45m, 5, 4.32m, 10, 8.21m);
        var (rest, parts) = OrderLineSplit.Split(line, [3], 2);
        Assert.Equal(37.05m, parts[0].Amount);
        Assert.Equal(1.85m, parts[0].DiscountAmount);
        Assert.Equal(3.52m, parts[0].VatAmount);
        Assert.Equal(49.40m, rest.Amount);
        Assert.Throws<ErpException>(() => OrderLineSplit.Split(line, [7], 2));         // dòng gốc phải còn số lượng
        Assert.Throws<ErpException>(() => OrderLineSplit.Split(line, [0.0001m], 2));   // quá 3 số lẻ
    }
}
