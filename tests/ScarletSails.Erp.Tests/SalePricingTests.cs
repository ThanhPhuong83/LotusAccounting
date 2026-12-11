using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

public class SalePricingTests
{
    [Theory]
    [InlineData(100_000, "markup", 30, 0, 130_000)]      // + 30% trên giá vốn
    [InlineData(100_000, "margin", 20, 0, 125_000)]      // lãi 20% trên giá bán: 100.000 / 0,8
    [InlineData(100_000, "add", 15_000, 0, 115_000)]
    [InlineData(83_333, "markup", 20, 1_000, 100_000)]   // 99.999,6 → làm tròn lên 100.000
    [InlineData(81_000, "markup", 20, 1_000, 98_000)]    // 97.200 → 98.000
    [InlineData(0, "markup", 20, 1_000, 0)]              // chưa có giá vốn
    public void Tinh_gia_ban(decimal cost, string method, decimal value, decimal roundTo, decimal expected)
        => Assert.Equal(expected, SalePricing.Price(cost, method, value, roundTo));

    [Fact]
    public void Lai_tren_gia_ban_phai_duoi_100()
        => Assert.Throws<ArgumentOutOfRangeException>(() => SalePricing.Price(100, "margin", 100, 0));
}
