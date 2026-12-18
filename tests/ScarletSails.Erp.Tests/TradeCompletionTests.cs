using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

/// <summary>Bảng giá, nhập trước xuất trước / đích danh, chi phí mua về sau.</summary>
public class TradeCompletionTests
{
    private static readonly ItemInfo Goods = new(1, "BAN01", "Bàn", "Cái", "goods", null, null, null, null, 2_200_000, true);
    private static readonly ItemInfo Wood = new(2, "GO01", "Gỗ", "Tấm", "material", "1521", null, null, null, 350_000, true);

    // ------------------------------------------------------------------ bảng giá

    private static PriceCandidate C(int list, int? partner, decimal minQty, decimal price, string? from = null)
        => new(list, $"BG{list}", partner, from is null ? null : DateTime.Parse(from), minQty, price, 0);

    [Fact]
    public void Price_partner_list_beats_general_and_quantity_tiers_apply()
    {
        PriceCandidate[] all = [C(1, null, 0, 100), C(1, null, 10, 90), C(2, 7, 0, 95), C(2, 7, 50, 80)];
        Assert.Equal(95, TradeRules.PickPrice(all, 7, 20)!.Price);     // bảng riêng của khách 7 trước bảng chung
        Assert.Equal(80, TradeRules.PickPrice(all, 7, 50)!.Price);     // mức số lượng cao nhất không vượt
        Assert.Equal(90, TradeRules.PickPrice(all, 8, 10)!.Price);     // khách khác: bảng chung, mức 10
        Assert.Equal(100, TradeRules.PickPrice(all, null, 1)!.Price);
        Assert.Null(TradeRules.PickPrice([C(2, 7, 0, 95)], 8, 5));     // bảng của khách khác không áp
        Assert.Null(TradeRules.PickPrice([C(1, null, 10, 90)], null, 5));
    }

    [Fact]
    public void Price_targeted_list_between_partner_and_general()
    {
        // Bảng chung 100 (mức 10: 90); bảng theo kênh 97; bảng theo kênh + khu vực 96; bảng riêng của khách 7 là 95.
        PriceCandidate[] all = [C(1, null, 0, 100), C(1, null, 10, 90), C(3, null, 0, 97) with { Spec = 1 }, C(4, null, 0, 96) with { Spec = 2 }];
        Assert.Equal(96, TradeRules.PickPrice(all, 8, 1)!.Price);      // khớp nhiều điều kiện hơn trước
        Assert.Equal(96, TradeRules.PickPrice(all, 8, 10)!.Price);     // bảng theo đối tượng trước bậc số lượng của bảng chung
        Assert.Equal(95, TradeRules.PickPrice([.. all, C(2, 7, 0, 95)], 7, 1)!.Price);   // bảng riêng của khách vẫn trước
    }

    [Fact]
    public void Price_same_tier_takes_newest_list()
    {
        PriceCandidate[] all = [C(1, null, 0, 100, "2026-01-01"), C(2, null, 0, 105, "2026-03-01")];
        Assert.Equal(105, TradeRules.PickPrice(all, null, 1)!.Price);
    }

    // ------------------------------------------------------------------ nhập trước xuất trước

    [Fact]
    public void Fifo_consumes_layers_in_order_and_sums_exactly()
    {
        CostLayer[] layers = [new(10, 1_000_000), new(5, 600_000), new(3, 400_000)];
        Assert.Equal(800_000, TradeRules.FifoCost(layers, 0, 8, 0));           // 8 × 100.000
        Assert.Equal(200_000 + 360_000, TradeRules.FifoCost(layers, 8, 5, 0)); // 2 còn lại lớp 1 + 3 × 120.000 lớp 2
        // Ba lần xuất 1/3 lớp lẻ: cộng lại đúng giá trị lớp, không lệch đồng nào.
        CostLayer[] odd = [new(3, 1_000_000)];
        var parts = new[] { TradeRules.FifoCost(odd, 0, 1, 0), TradeRules.FifoCost(odd, 1, 1, 0), TradeRules.FifoCost(odd, 2, 1, 0) };
        Assert.Equal(1_000_000, parts.Sum());
        Assert.Equal([333_333m, 333_334m, 333_333m], parts);
    }

    [Fact]
    public void Fifo_beyond_layers_uses_last_layer_price_or_fallback()
    {
        CostLayer[] layers = [new(2, 200_000), new(1, 150_000)];
        Assert.Equal(150_000 + 300_000, TradeRules.FifoCost(layers, 2, 3, 0));  // 1 ở lớp 2 + 2 vượt theo giá lớp cuối
        Assert.Equal(70_000, TradeRules.FifoCost([], 0, 2, 35_000));
    }

    // ------------------------------------------------------------------ chi phí mua về sau

    [Fact]
    public void Purchase_cost_voucher_allocates_by_source_value_and_posts_vat()
    {
        var cp = TradeTypes.Get("CP");
        var a = TradeRules.ComputeLine(cp, 1, new TradeLineInput(1, 1, null, null, 10, null, null, null, null, "1561", null, null, 101), Goods, null);
        var b = TradeRules.ComputeLine(cp, 2, new TradeLineInput(2, 1, null, null, 30, null, null, null, null, "1521", null, null, 102), Wood, null);
        Assert.Equal(0, a.Amount);
        Assert.Equal("1521", b.Account);          // TK của dòng nhập nguồn
        Assert.Equal(101, a.SourceLineId);
        TradeCost[] costs = [new(1, "Cước tàu", "331", 9, 1_200_000, 10, 120_000), new(2, "Bốc xếp", "331", 9, 300_000)];
        var alloc = TradeRules.AllocateCosts([a, b], costs, "value", [25_000_000m, 75_000_000m]);
        Assert.Equal([300_000m, 900_000m], alloc[0]);
        Assert.Equal([75_000m, 225_000m], alloc[1]);
        Assert.Equal(375_000, a.ExtraCost);
        Assert.Equal(1_125_000, b.ExtraCost);

        var p = TradeRules.BuildPostings(cp, "331", [a, b], costs, alloc);
        Assert.Contains(p, x => x is { Debit: "1561", Credit: "331", Amount: 375_000, PartnerId: 9, VatRate: null });
        Assert.Contains(p, x => x is { Debit: "1521", Credit: "331", Amount: 1_125_000 });
        Assert.Contains(p, x => x is { Debit: "1331", Credit: "331", Amount: 120_000, VatRate: 10, VatBase: 1_200_000 });
        Assert.Equal(3, p.Count);
    }

    [Fact]
    public void Foreign_cost_voucher_splits_fc_across_postings_exactly()
    {
        var cp = TradeTypes.Get("CP");
        var a = TradeRules.ComputeLine(cp, 1, new TradeLineInput(1, 1, null, null, 10, null, null, null, null, "1561", null, null, 101), Goods, null);
        var b = TradeRules.ComputeLine(cp, 2, new TradeLineInput(2, 1, null, null, 30, null, null, null, null, "1521", null, null, 102), Wood, null);
        // Cước tàu 1.000,01 USD × 25.400 = 25.400.254 VND; thuế 10% = 100,00 USD = 2.540.000 VND.
        TradeCost[] costs = [new(1, "Cước tàu", "331", 9, 25_400_254, 10, 2_540_000, 1_000.01m, 100m)];
        var alloc = TradeRules.AllocateCosts([a, b], costs, "value", [1_000_000m, 2_000_000m]);
        var exp = TradeRules.ExpensedPart(alloc, [0.5m, 0m]);   // dòng a đã bán một nửa
        var p = TradeRules.BuildPostings(cp, "331", [a, b], costs, alloc, exp, 2);
        var toPayable = p.Where(x => x.Credit == "331").ToList();
        Assert.Equal(1_100.01m, toPayable.Sum(x => x.AmountFc));                 // công nợ nguyên tệ = hoá đơn (chi phí + thuế)
        Assert.Equal(25_400_254 + 2_540_000, toPayable.Sum(x => x.Amount));
        Assert.Contains(p, x => x is { Debit: "1331", AmountFc: 100m, Amount: 2_540_000 });
        // Nguyên tệ theo tỷ lệ VND: 1561 kho 1/6, 632 1/6, 1521 2/3.
        Assert.Equal(166.67m, p.Single(x => x.Debit == "1561").AmountFc);
        Assert.Equal(166.67m, p.Single(x => x.Debit == "632").AmountFc);
        Assert.Equal(666.67m, p.Single(x => x.Debit == "1521").AmountFc);
        // Chứng từ VND / chi phí trên hoá đơn mua: không có nguyên tệ.
        Assert.All(TradeRules.BuildPostings(cp, "331", [a, b], [new(1, "Cước", "331", 9, 3_000_000)],
            TradeRules.AllocateCosts([a, b], [new(1, "Cước", "331", 9, 3_000_000)], "value", [1m, 2m])), x => Assert.Equal(0, x.AmountFc));
    }

    [Theory]
    [InlineData(100, new[] { 1.0, 1.0, 1.0 }, new[] { 33.33, 33.33, 33.34 })]
    [InlineData(10, new[] { 0.0, 5.0, 0.0, 5.0 }, new[] { 0.0, 5.0, 0.0, 5.0 })]
    [InlineData(0, new[] { 1.0, 2.0 }, new[] { 0.0, 0.0 })]
    [InlineData(7, new[] { 0.0, 0.0 }, new[] { 0.0, 0.0 })]
    public void SplitFc_sums_exactly_and_skips_zero_parts(double fc, double[] parts, double[] expected)
        => Assert.Equal(expected.Select(x => (decimal)x), TradeRules.SplitFc((decimal)fc, parts.Select(x => (decimal)x).ToList(), 2));

    [Fact]
    public void Late_cost_goes_to_cogs_for_units_sold_before_it()
    {
        var cp = TradeTypes.Get("CP");
        var a = TradeRules.ComputeLine(cp, 1, new TradeLineInput(1, 1, null, null, 10, null, null, null, null, "1561", null, null, 101), Goods, null);
        TradeCost[] costs = [new(1, "Cước", "331", 9, 200_000), new(2, "Bốc xếp", "331", 9, 100_000)];
        var alloc = TradeRules.AllocateCosts([a], costs, "value", [1_000_000m]);
        // 6/10 đã bán trước khi có chi phí → 60% chi phí vào giá vốn.
        var exp = TradeRules.ExpensedPart(alloc, [0.6m]);
        Assert.Equal(120_000, exp[0][0]);
        Assert.Equal(60_000, exp[1][0]);
        var p = TradeRules.BuildPostings(cp, "331", [a], costs, alloc, exp);
        Assert.Contains(p, x => x is { Debit: "1561", Credit: "331", Amount: 120_000 });   // 80.000 + 40.000 vào kho
        Assert.Contains(p, x => x is { Debit: "632", Credit: "331", Amount: 180_000 });    // phần hàng đã bán
        Assert.Equal(300_000, p.Sum(x => x.Amount));
        // Bán hết: toàn bộ vào giá vốn; chưa bán: toàn bộ vào kho.
        Assert.Equal(200_000, TradeRules.ExpensedPart(alloc, [1m])[0][0]);
        Assert.Equal(0, TradeRules.ExpensedPart(alloc, [0m])[0][0]);
    }

    [Fact]
    public void Lot_layers_spread_late_cost_only_over_units_left()
    {
        // Lô 10 cái giá 1.000.000; đã bán 6 khi có chi phí 80.000 (phần vào kho): 4 cái còn lại mỗi cái +20.000.
        var layers = TradeRules.LotLayers(10, 1_000_000, [(6m, 80_000m, 0m)]);
        Assert.Equal([new CostLayer(6, 600_000), new CostLayer(4, 480_000)], layers);
        Assert.Equal(600_000, TradeRules.FifoCost(layers, 0, 6, 0));         // tính lại lần bán trước: không đổi
        Assert.Equal(480_000, TradeRules.FifoCost(layers, 6, 4, 0));
        // Hai chi phí ở hai thời điểm: tổng các lớp đúng bằng lô + chi phí.
        var two = TradeRules.LotLayers(3, 1_000_000, [(0m, 100_000m, 0m), (1m, 50_000m, 0m)]);
        Assert.Equal(1_150_000, two.Sum(x => x.Value));
        Assert.Equal(3, two.Sum(x => x.Quantity));
        Assert.Equal(1_000_000 / 3m + 100_000 / 3m, two[0].Value, 0);
        // Không có chi phí: một lớp.
        Assert.Single(TradeRules.LotLayers(5, 500_000, []));
    }

    [Fact]
    public void Purchase_return_posts_difference_between_stock_value_and_refund()
    {
        var tm = TradeTypes.Get("TM");
        var l = TradeRules.ComputeLine(tm, 1, new TradeLineInput(1, 1, null, null, 2, 1_000_000, null, null, 10, null, null, null), Goods, null);
        l.CostAmount = 2_100_000;   // giá nhập thực tế gồm cước phân bổ
        var p = TradeRules.BuildPostings(tm, "331", [l]);
        Assert.Contains(p, x => x is { Debit: "331", Credit: "1561", Amount: 2_000_000 });
        Assert.Contains(p, x => x is { Debit: "331", Credit: "1331", Amount: 200_000 });
        Assert.Contains(p, x => x is { Debit: "632", Credit: "1561", Amount: 100_000 });
        l.CostAmount = 1_950_000;
        Assert.Contains(TradeRules.BuildPostings(tm, "331", [l]), x => x is { Debit: "1561", Credit: "632", Amount: 50_000 });
        l.CostAmount = l.NetVnd;
        Assert.Equal(2, TradeRules.BuildPostings(tm, "331", [l]).Count);
    }

    [Fact]
    public void Returns_and_cost_vouchers_name_their_source_types()
    {
        Assert.Equal(["HD"], TradeTypes.SourceTypes(TradeTypes.Get("TL").Kind));
        Assert.Equal(["MH"], TradeTypes.SourceTypes(TradeTypes.Get("TM").Kind));
        Assert.Equal(["MH", "NK"], TradeTypes.SourceTypes(TradeTypes.Get("CP").Kind));
        Assert.Empty(TradeTypes.SourceTypes(TradeTypes.Get("HD").Kind));
        Assert.True(TradeTypes.AllowsForeignCurrency(TradeTypes.Get("CP").Kind));   // 081: hoá đơn chi phí ngoại tệ
    }
}
