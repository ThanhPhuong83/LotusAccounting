using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

public class SalesAllowanceTests
{
    private static readonly ItemInfo Goods = new(1, "H1", "Hang", "Cái", "goods", null, null, null, null, 0, true);

    [Fact]
    public void Allowance_reduces_revenue_and_vat_without_stock_or_cogs()
    {
        var def = TradeTypes.Effective(TradeTypes.Get("TL"), true);
        Assert.Equal((TradeKind.SaleAllowance, StockMove.None), (def.Kind, def.Move));
        // Không chọn kho vẫn hợp lệ (hàng có theo dõi kho).
        var l = TradeRules.ComputeLine(def, 1, new TradeLineInput(1, null, null, null, 10, 20_000, null, null, 10, null, null, null), Goods, null);
        Assert.Null(l.WarehouseId);
        var p = TradeRules.BuildPostings(def, "131", [l], null, null, null, 0);
        Assert.Equal([("5213", "131", 200_000m), ("33311", "131", 20_000m)], p.Select(x => (x.Debit, x.Credit, x.Amount)).ToArray());
    }

    [Fact]
    public void Only_returns_become_allowance()
    {
        Assert.Equal(TradeKind.Sale, TradeTypes.Effective(TradeTypes.Get("HD"), true).Kind);
        Assert.Equal(TradeKind.SaleReturn, TradeTypes.Effective(TradeTypes.Get("TL"), false).Kind);
    }
}

public class VatLineRuleTests
{
    [Theory]
    [InlineData("1331", "331", true)]     // thuế đầu vào
    [InlineData("131", "33311", true)]    // thuế đầu ra
    [InlineData("331", "1331", true)]     // điều chỉnh giảm thuế đầu vào (giảm giá hàng mua)
    [InlineData("33311", "131", true)]    // điều chỉnh giảm thuế đầu ra
    [InlineData("33311", "1331", false)]  // khấu trừ
    [InlineData("1331", "33311", false)]
    [InlineData("6427", "1111", false)]
    public void Vat_line_directions(string debit, string credit, bool expected) => Assert.Equal(expected, VoucherRules.IsVatLine(debit, credit));

    [Fact]
    public void Negative_purchase_cost_posts_reversed()
    {
        var item = new ItemInfo(1, "H1", "Hang", "Cái", "goods", null, null, null, null, 0, true);
        var def = TradeTypes.Effective(TradeTypes.Get("CP"), true);
        Assert.Equal("Giảm giá hàng mua", def.Name);
        var l = TradeRules.ComputeLine(def, 1, new TradeLineInput(1, 1, null, null, 10, null, null, null, null, null, null, null), item, null);
        TradeCost[] costs = [new(1, null, "331", null, -200_000, 10, -20_000)];
        var alloc = new[] { new[] { -200_000m } };
        var expensed = new[] { new[] { -80_000m } };
        var p = TradeRules.BuildPostings(def, "331", [l], costs, alloc, expensed, 0);
        Assert.Equal([("331", "1561", 120_000m), ("331", "632", 80_000m), ("331", "1331", 20_000m)], p.Select(x => (x.Debit, x.Credit, x.Amount)).ToArray());
        Assert.Equal(200_000m, p.Single(x => x.Credit == "1331").VatBase);
    }
}
