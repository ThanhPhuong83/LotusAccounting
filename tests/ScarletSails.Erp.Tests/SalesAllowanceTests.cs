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
