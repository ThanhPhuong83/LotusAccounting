using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Tests;

/// <summary>Mua, bán bằng ngoại tệ; phân bổ chi phí mua; đánh giá chênh lệch tỷ giá.</summary>
public class TradeFxTests
{
    private static readonly ItemInfo Goods = new(1, "BAN01", "Bàn", "Cái", "goods", null, null, null, null, 2_200_000, true);
    private static readonly ItemInfo Material = new(2, "GO01", "Gỗ", "Tấm", "material", null, null, null, null, 350_000, true);
    private static readonly ItemInfo Service = new(3, "DV01", "Lắp đặt", "Lần", "service", null, null, null, "6417", 0, true);

    private static TradeLineInput In(int item, decimal qty, decimal price, decimal? vat = null, decimal? discRate = null)
        => new(item, 1, null, null, qty, price, discRate, null, vat, null, null, null);

    [Fact]
    public void Foreign_currency_line_keeps_cents_and_converts_per_line()
    {
        var l = TradeRules.ComputeLine(TradeTypes.Get("HD"), 1, In(1, 3, 10.15m, vat: 10), Goods, null, decimals: 2);
        Assert.Equal(30.45m, l.Amount);
        Assert.Equal(3.05m, l.VatAmount);          // 3,045 làm tròn 2 số lẻ
        TradeRules.Convert([l], 25_000);
        Assert.Equal(761_250, l.NetVnd);
        Assert.Equal(76_250, l.VatVnd);
    }

    [Fact]
    public void Vnd_line_defaults_vnd_amounts_to_document_amounts()
    {
        var l = TradeRules.ComputeLine(TradeTypes.Get("HD"), 1, In(1, 3, 333_333, vat: 10, discRate: 5), Goods, null);
        Assert.Equal(l.Net, l.NetVnd);
        Assert.Equal(l.VatAmount, l.VatVnd);
    }

    [Fact]
    public void Sale_postings_carry_foreign_amount_except_cost_of_goods()
    {
        var type = TradeTypes.Get("HD");
        var l = TradeRules.ComputeLine(type, 1, In(1, 2, 100m, vat: 10), Goods, null, decimals: 2);
        TradeRules.Convert([l], 25_000);
        l.CostAmount = 4_000_000;
        var p = TradeRules.BuildPostings(type, "1312", [l]);
        Assert.Contains(p, x => x is { Debit: "1312", Credit: "5111", Amount: 5_000_000, AmountFc: 200m });
        Assert.Contains(p, x => x is { Debit: "1312", Credit: "33311", Amount: 500_000, AmountFc: 20m });
        Assert.Contains(p, x => x is { Debit: "632", Credit: "1561", Amount: 4_000_000, AmountFc: 0 });
    }

    [Fact]
    public void Purchase_costs_allocate_by_value_or_quantity_to_stock_lines_only()
    {
        var mh = TradeTypes.Get("MH");
        var a = TradeRules.ComputeLine(mh, 1, In(1, 10, 100m), Goods, null, 2);     // 1.000 USD
        var b = TradeRules.ComputeLine(mh, 2, In(2, 30, 100m), Material, null, 2);  // 3.000 USD
        var s = TradeRules.ComputeLine(mh, 3, In(3, 1, 50m), Service, null, 2);
        List<TradeLine> lines = [a, b, s];
        TradeRules.Convert(lines, 25_000);
        TradeCost[] costs = [new(1, "Vận chuyển", "3311", 7, 1_000_001), new(2, "Thuế nhập khẩu", "3333", null, 400_000)];

        var byValue = TradeRules.AllocateCosts(lines, costs, "value");
        Assert.Equal([250_000m, 750_001m, 0m], byValue[0]);    // dòng hàng cuối nhận phần lẻ
        Assert.Equal([100_000m, 300_000m, 0m], byValue[1]);
        Assert.Equal(350_000, a.ExtraCost);
        Assert.Equal(0, s.ExtraCost);

        var byQty = TradeRules.AllocateCosts(lines, costs, "quantity");
        Assert.Equal([250_000m, 750_001m, 0m], byQty[0]);       // 10 : 30
        Assert.Equal(1_400_001, lines.Sum(l => l.ExtraCost));

        var p = TradeRules.BuildPostings(mh, "3311", lines, costs, byValue);
        Assert.Contains(p, x => x is { Debit: "1561", Credit: "3311", Amount: 250_000, AmountFc: 0, PartnerId: 7 });
        Assert.Contains(p, x => x is { Debit: "152", Credit: "3333", Amount: 300_000, PartnerId: null });
        Assert.Contains(p, x => x is { Debit: "1561", Credit: "3311", Amount: 25_000_000, AmountFc: 1_000m, PartnerId: null });
    }

    [Fact]
    public void Purchase_costs_need_a_stock_line_and_valid_method()
    {
        var mh = TradeTypes.Get("MH");
        var s = TradeRules.ComputeLine(mh, 1, In(3, 1, 50m), Service, null);
        TradeCost[] costs = [new(1, null, "3311", null, 100)];
        Assert.Throws<ErpException>(() => TradeRules.AllocateCosts([s], costs, "value"));
        Assert.Throws<ErpException>(() => TradeRules.AllocateCosts([s], costs, "weight"));
        Assert.Empty(TradeRules.AllocateCosts([s], [], "value")[0..]);
    }

    [Fact]
    public void Only_receivable_payable_documents_allow_foreign_currency()
    {
        Assert.True(TradeTypes.AllowsForeignCurrency(TradeTypes.Get("HD").Kind));
        Assert.True(TradeTypes.AllowsForeignCurrency(TradeTypes.Get("TM").Kind));
        Assert.False(TradeTypes.AllowsForeignCurrency(TradeTypes.Get("NK").Kind));
        Assert.False(TradeTypes.AllowsForeignCurrency(TradeTypes.Get("CK").Kind));
    }

    // ------------------------------------------------------------------ chênh lệch tỷ giá

    [Fact]
    public void Fx_revaluation_gains_losses_realized_and_missing_rate()
    {
        var missing = new List<string>();
        var lines = PeriodEndRules.FxRevaluation(
        [
            new("1122", null, "USD", 1_000, 25_000_000),       // tiền USD: tỷ giá tăng → lãi
            new("3311", 7, "USD", -1_000, -25_000_000),        // phải trả USD: tỷ giá tăng → lỗ
            new("1311", 5, "USD", 0, 200_000),                 // đã thu hết USD, còn dư VND → lỗ đã thực hiện
            new("1311", 6, "EUR", 100, 2_700_000),             // chưa có tỷ giá EUR
            new("1311", 8, "USD", 10, 255_000),                // đã đúng
        ], new Dictionary<string, decimal> { ["USD"] = 25_500 }, missing);
        Assert.Equal(3, lines.Count);
        Assert.Contains(lines, l => l is { Debit: "1122", Credit: "515", Amount: 500_000, Currency: "USD" });
        Assert.Contains(lines, l => l is { Debit: "635", Credit: "3311", Amount: 500_000, PartnerId: 7 });
        Assert.Contains(lines, l => l is { Debit: "635", Credit: "1311", Amount: 200_000, PartnerId: 5 } && l.Description.Contains("đã thực hiện"));
        Assert.Equal(["EUR"], missing);
    }

    [Fact]
    public void Cash_flow_puts_cash_revaluation_in_line_61_both_methods()
    {
        FsBalance[] opening = [new("1122", null, 25_000_000), new("4111", null, -25_000_000)];
        FsBalance[] end = [new("1122", null, 25_500_000), new("4111", null, -25_000_000), new("515", null, -500_000)];
        FsMovement[] moves = [new("1122", "#FX", 500_000, 0), new("515", "#FX", 0, 500_000)];
        var direct = FinancialReports.Evaluate(FinancialReports.CashFlow, new FsData([], moves), 25_000_000);
        Assert.Equal(0, direct["50"]);
        Assert.Equal(500_000, direct["61"]);
        Assert.Equal(25_500_000, direct["70"]);

        var indirect = FinancialReports.Evaluate(FinancialReports.CashFlowIndirect, new FsData(end, moves, opening), 25_000_000);
        Assert.Equal(500_000, indirect["01"]);
        Assert.Equal(-500_000, indirect["04"]);
        Assert.Equal(0, indirect["05"]);
        Assert.Equal(0, indirect["16"]);
        Assert.Equal(0, indirect["20"]);
        Assert.Equal(25_500_000, indirect["70"]);
    }
}
