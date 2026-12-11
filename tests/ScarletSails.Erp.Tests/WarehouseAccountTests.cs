using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

public class WarehouseAccountTests
{
    private static readonly ItemInfo Goods = new(1, "H1", "Hang", "Cái", "goods", null, null, null, null, 0, true);
    private static readonly Dictionary<int, string> Accounts = new() { [9] = "157" };

    private static TradeLine Line(string type, int wh, int? to, decimal cost)
    {
        var l = TradeRules.ComputeLine(TradeTypes.Get(type), 1, new TradeLineInput(1, wh, to, null, 10, type == "HD" ? 150_000 : null, null, null, null, null, null, null),
            Goods, null, 0, Accounts);
        l.CostAmount = cost;
        return l;
    }

    [Fact]
    public void Transfer_to_consignment_warehouse_posts_157()
    {
        var p = TradeRules.BuildPostings(TradeTypes.Get("CK"), "", [Line("CK", 1, 9, 1_000_000)], null, null, null, 0);
        Assert.Equal([("157", "1561", 1_000_000m)], p.Select(x => (x.Debit, x.Credit, x.Amount)).ToArray());
        var back = TradeRules.BuildPostings(TradeTypes.Get("CK"), "", [Line("CK", 9, 1, 200_000)], null, null, null, 0);
        Assert.Equal([("1561", "157", 200_000m)], back.Select(x => (x.Debit, x.Credit, x.Amount)).ToArray());
    }

    [Fact]
    public void Transfer_between_plain_warehouses_posts_nothing()
        => Assert.Empty(TradeRules.BuildPostings(TradeTypes.Get("CK"), "", [Line("CK", 1, 2, 1_000_000)], null, null, null, 0));

    [Fact]
    public void Sale_from_consignment_warehouse_credits_157()
    {
        var p = TradeRules.BuildPostings(TradeTypes.Get("HD"), "131", [Line("HD", 9, null, 1_000_000)], null, null, null, 0);
        Assert.Contains(p, x => x.Debit == "632" && x.Credit == "157" && x.Amount == 1_000_000m);
        Assert.DoesNotContain(p, x => x.Credit == "1561");
    }
}
