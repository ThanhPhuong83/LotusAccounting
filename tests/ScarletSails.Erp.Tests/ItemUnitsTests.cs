using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Tests;

/// <summary>Đơn vị tính quy đổi (140).</summary>
public class ItemUnitsTests
{
    private static readonly ItemInfo Water = new(1, "NUOC", "Nước suối", "Chai", "goods", null, null, null, null, 0, true);

    private static TradeLineInput In(decimal qty, decimal price, string? uom = null, decimal? factor = null, decimal? disc = null)
        => new(1, 1, null, null, 0, null, disc, null, 10, null, null, null, Uom: uom, UomQuantity: qty, UomPrice: price, UomFactor: factor);

    [Fact]
    public void Line_in_alternate_unit_keeps_entered_amount()
    {
        var l = TradeRules.ComputeLine(TradeTypes.Get("MH"), 1, In(100, 100_001, "Thùng", 24), Water, null);
        Assert.Equal(2400m, l.Quantity);
        Assert.Equal(10_000_100m, l.Amount);          // không phải 2.400 × 4.166,71 = 10.000.104
        Assert.Equal(4166.71m, l.UnitPrice);
        Assert.Equal("Thùng", l.Uom);
        Assert.Equal(100m, l.UomQuantity);
        Assert.Equal(100_001m, l.UomPrice);
        Assert.Equal(1_000_010m, l.VatAmount);
        var d = TradeRules.ComputeLine(TradeTypes.Get("HD"), 1, In(2, 40_000, "Lốc", 6, disc: 10), Water, null);
        Assert.Equal((12m, 80_000m, 8_000m), (d.Quantity, d.Amount, d.DiscountAmount));
    }

    [Fact]
    public void Base_unit_or_missing_factor_is_plain_line()
    {
        var l = TradeRules.ComputeLine(TradeTypes.Get("HD"), 1, new TradeLineInput(1, 1, null, null, 5, 7_000, null, null, 10, null, null, null), Water, null);
        Assert.Null(l.Uom);
        Assert.Equal(35_000m, l.Amount);
    }

    [Fact]
    public void Converted_quantity_over_three_decimals_is_rejected()
    {
        var e = Assert.Throws<ErpException>(() => TradeRules.ComputeLine(TradeTypes.Get("HD"), 1, In(0.001m, 1, "Gói", 0.5m), Water, null));
        Assert.Contains("quá 3 số lẻ", e.Message);
        Assert.Throws<ErpException>(() => TradeRules.ComputeLine(TradeTypes.Get("HD"), 1, In(1, 1.234m, "Thùng", 24), Water, null));
    }

    [Fact]
    public void Validate_unit_set()
    {
        ItemUnitInput U(string u, decimal f, bool s = false, bool p = false) => new(u, f, s, p);
        Assert.Null(ItemUnits.Validate("Chai", [U("Thùng", 24, p: true), U("Lốc", 6, s: true)]));
        Assert.Contains("đơn vị cơ bản", ItemUnits.Validate("Chai", [U("chai", 2)]));
        Assert.Contains("hệ số", ItemUnits.Validate("Chai", [U("Thùng", 0)]));
        Assert.Null(ItemUnits.Validate("Cái", [U("Chiếc", 1)]));        // hai tên gọi của cùng một đơn vị
        Assert.Contains("trùng", ItemUnits.Validate("Chai", [U("Thùng", 24), U("thùng", 12)]));
        Assert.Contains("mặc định khi bán", ItemUnits.Validate("Chai", [U("Thùng", 24, s: true), U("Lốc", 6, s: true)]));
    }
}
