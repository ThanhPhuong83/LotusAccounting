using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Tests;

public class TradeRulesTests
{
    private static readonly ItemInfo Goods = new(1, "BAN01", "Bàn", "Cái", "goods", null, null, null, null, 2_200_000, true);
    private static readonly ItemInfo Material = new(2, "GO01", "Gỗ", "Tấm", "material", null, null, null, null, 350_000, true);
    private static readonly ItemInfo Service = new(3, "DV01", "Lắp đặt", "Lần", "service", null, null, null, "6417", 0, true);
    private static readonly ItemInfo ServiceNoExpense = new(4, "DV02", "Vận chuyển", "Chuyến", "service", null, null, null, null, 0, true);

    private static TradeLineInput In(int item, decimal qty, decimal? price = null, decimal? discRate = null, decimal? vat = null,
        decimal? discAmount = null, int? wh = 1, int? toWh = null, string? account = null)
        => new(item, wh, toWh, null, qty, price, discRate, discAmount, vat, account, null, null);

    [Fact]
    public void Line_computes_amount_discount_and_vat_with_rounding()
    {
        var l = TradeRules.ComputeLine(TradeTypes.Get("HD"), 1, In(1, 3, 333_333, discRate: 5, vat: 10), Goods, null);
        Assert.Equal(999_999, l.Amount);
        Assert.Equal(50_000, l.DiscountAmount);       // 49.999,95 làm tròn
        Assert.Equal(95_000, l.VatAmount);           // (999.999 − 50.000) × 10% = 94.999,9 → 95.000
        Assert.Equal("5111", l.Account);
    }

    [Fact]
    public void Default_accounts_follow_item_type()
    {
        Assert.Equal("1561", Goods.InventoryAcc);
        Assert.Equal("152", Material.InventoryAcc);
        Assert.Equal("5113", Service.RevenueAcc);
        Assert.Equal("632", Goods.CogsAcc);
        var purchase = TradeRules.ComputeLine(TradeTypes.Get("MH"), 1, In(3, 1, 100), Service, null);
        Assert.Equal("6417", purchase.Account);
    }

    [Fact]
    public void Purchase_of_service_without_expense_account_is_rejected()
    {
        var ex = Assert.Throws<ErpException>(() => TradeRules.ComputeLine(TradeTypes.Get("MH"), 2, In(4, 1, 100), ServiceNoExpense, null));
        Assert.Contains("TK chi phí", ex.Message);
    }

    [Theory]
    [InlineData("NK")]
    [InlineData("XK")]
    [InlineData("CK")]
    [InlineData("TM")]
    public void Service_not_allowed_in_stock_vouchers(string type)
    {
        Assert.Throws<ErpException>(() => TradeRules.ComputeLine(TradeTypes.Get(type), 1, In(3, 1, 100, toWh: 2), Service, null));
    }

    [Fact]
    public void Transfer_requires_different_warehouses()
    {
        var ex = Assert.Throws<ErpException>(() => TradeRules.ComputeLine(TradeTypes.Get("CK"), 1, In(1, 2, wh: 1, toWh: 1), Goods, null));
        Assert.Contains("khác nhau", ex.Message);
    }

    [Fact]
    public void Quantity_and_discount_are_validated()
    {
        Assert.Throws<ErpException>(() => TradeRules.ComputeLine(TradeTypes.Get("HD"), 1, In(1, 0, 100), Goods, null));
        Assert.Throws<ErpException>(() => TradeRules.ComputeLine(TradeTypes.Get("HD"), 1, In(1, 1.0001m, 100), Goods, null));
        Assert.Throws<ErpException>(() => TradeRules.ComputeLine(TradeTypes.Get("HD"), 1, In(1, 1, 100, discAmount: 101), Goods, null));
        Assert.Throws<ErpException>(() => TradeRules.ComputeLine(TradeTypes.Get("HD"), 1, In(1, 1, 100, discRate: 120), Goods, null));
    }

    [Fact]
    public void Sale_posts_revenue_vat_and_cost_grouped_by_account_pair()
    {
        var type = TradeTypes.Get("HD");
        var a = TradeRules.ComputeLine(type, 1, In(1, 10, 3_500_000, discRate: 5, vat: 10), Goods, null);
        a.CostAmount = 22_250_000;
        var b = TradeRules.ComputeLine(type, 2, In(1, 2, 3_500_000, vat: 10), Goods, null);
        b.CostAmount = 4_450_000;
        var c = TradeRules.ComputeLine(type, 3, In(3, 1, 2_000_000, vat: 10), Service, null);

        var p = TradeRules.BuildPostings(type, "131", [a, b, c]);
        Assert.Contains(p, x => x is { Debit: "131", Credit: "5111", Amount: 40_250_000 });
        Assert.Contains(p, x => x is { Debit: "131", Credit: "5113", Amount: 2_000_000 });
        Assert.Contains(p, x => x is { Debit: "131", Credit: "33311", Amount: 4_225_000 });
        Assert.Contains(p, x => x is { Debit: "632", Credit: "1561", Amount: 26_700_000 });
        Assert.Equal(4, p.Count);
    }

    [Fact]
    public void Sale_return_reverses_revenue_and_restocks_at_cost()
    {
        var type = TradeTypes.Get("TL");
        var l = TradeRules.ComputeLine(type, 1, In(1, 1, 3_500_000, discRate: 5, vat: 10), Goods, null);
        l.CostAmount = 2_225_000;
        var p = TradeRules.BuildPostings(type, "131", [l]);
        Assert.Contains(p, x => x is { Debit: "5212", Credit: "131", Amount: 3_325_000 });
        Assert.Contains(p, x => x is { Debit: "33311", Credit: "131", Amount: 332_500 });
        Assert.Contains(p, x => x is { Debit: "1561", Credit: "632", Amount: 2_225_000 });
    }

    [Fact]
    public void Purchase_and_purchase_return_use_net_amount()
    {
        var mh = TradeTypes.Get("MH");
        var l = TradeRules.ComputeLine(mh, 1, In(2, 50, 350_000, discAmount: 500_000, vat: 10), Material, null);
        var p = TradeRules.BuildPostings(mh, "331", [l]);
        Assert.Contains(p, x => x is { Debit: "152", Credit: "331", Amount: 17_000_000 });
        Assert.Contains(p, x => x is { Debit: "1331", Credit: "331", Amount: 1_700_000 });

        var tm = TradeTypes.Get("TM");
        var r = TradeRules.ComputeLine(tm, 1, In(2, 5, 350_000, vat: 10), Material, null);
        var q = TradeRules.BuildPostings(tm, "331", [r]);
        Assert.Contains(q, x => x is { Debit: "331", Credit: "152", Amount: 1_750_000 });
        Assert.Contains(q, x => x is { Debit: "331", Credit: "1331", Amount: 175_000 });
    }

    [Fact]
    public void Stock_in_out_and_transfer_postings()
    {
        var nk = TradeRules.ComputeLine(TradeTypes.Get("NK"), 1, In(1, 4, 2_000_000), Goods, null);
        Assert.Single(TradeRules.BuildPostings(TradeTypes.Get("NK"), "154", [nk]), x => x is { Debit: "1561", Credit: "154", Amount: 8_000_000 });

        var xk = TradeRules.ComputeLine(TradeTypes.Get("XK"), 1, In(2, 20), Material, null);
        xk.CostAmount = 7_000_000;
        Assert.Single(TradeRules.BuildPostings(TradeTypes.Get("XK"), "621", [xk]), x => x is { Debit: "621", Credit: "152", Amount: 7_000_000 });

        var ck = TradeRules.ComputeLine(TradeTypes.Get("CK"), 1, In(1, 3, wh: 1, toWh: 2), Goods, null);
        ck.CostAmount = 6_600_000;
        Assert.Empty(TradeRules.BuildPostings(TradeTypes.Get("CK"), "", [ck]));
    }

    [Fact]
    public void Zero_vat_and_free_lines_produce_no_empty_postings()
    {
        var type = TradeTypes.Get("HD");
        var l = TradeRules.ComputeLine(type, 1, In(3, 1, 0, vat: 0), Service, null);
        Assert.Empty(TradeRules.BuildPostings(type, "131", [l]));
        Assert.Equal(0m, l.VatRate);
    }

    [Fact]
    public void Average_cost_and_last_unit_takes_remaining_value()
    {
        Assert.Equal(2_225_000m, TradeRules.AverageCost(80, 178_000_000, 1));
        Assert.Equal(99m, TradeRules.AverageCost(0, 0, 99));
        // 3 cái trị giá 100 → bình quân 33,3333; xuất 2 = 67, xuất nốt 1 = phần còn lại 33 (không lệch số lẻ).
        var avg = TradeRules.AverageCost(3, 100, 0);
        Assert.Equal(67m, TradeRules.CostOf(2, avg, 3, 100));
        Assert.Equal(33m, TradeRules.CostOf(1, avg, 1, 33));
    }

    [Theory]
    // 3 hộp giá vốn 100 đồng nhập lại từng hộp: cộng đúng 100, không lệch do làm tròn.
    [InlineData(3, 100, 0, 1, 33)]
    [InlineData(3, 100, 1, 1, 34)]
    [InlineData(3, 100, 2, 1, 33)]
    [InlineData(3, 100, 0, 3, 100)]
    [InlineData(48, 288000, 0, 12, 72000)]
    [InlineData(5, 0, 0, 2, 0)]
    public void Delivery_return_cost_is_cumulative(decimal shipped, decimal cost, decimal before, decimal quantity, decimal expected)
        => Assert.Equal(expected, TradeRules.DeliveryReturnCost(shipped, cost, before, quantity));
}
