using ScarletSails.Erp.Api.Domain;
using Xunit;
using static ScarletSails.Erp.Api.Domain.Consolidation;

namespace ScarletSails.Erp.Tests;

public class ConsolidationTests
{
    [Fact]
    public void Matching_receivable_and_payable_are_eliminated_on_both_sides()
    {
        var r = EliminateBalances([new("A", "B", "131", 110, 0), new("B", "A", "331", 0, 110)]);
        Assert.Equal(-110m, r.Deltas["131"]);
        Assert.Equal(-110m, r.Deltas["311"]);
        Assert.Empty(r.Notes);
    }

    [Fact]
    public void Mismatched_balances_eliminate_the_smaller_side_and_report_the_gap()
    {
        var r = EliminateBalances([new("A", "B", "131", 110, 0), new("B", "A", "331", 0, 100)]);
        Assert.Equal((-100m, -100m), (r.Deltas["131"], r.Deltas["311"]));
        Assert.Contains("chênh 10", r.Notes.Single());
    }

    [Fact]
    public void Matched_amount_is_spread_over_each_sides_lines()
    {
        var r = EliminateBalances([new("A", "B", "131", 60, 0), new("A", "B", "138", 50, 0), new("B", "A", "331", 0, 110)]);
        Assert.Equal((-60m, -50m, -110m), (r.Deltas["131"], r.Deltas["136"], r.Deltas["311"]));
        Assert.Equal(3, r.Rows.Count);
    }

    [Fact]
    public void Intra_group_sale_removes_revenue_and_the_buyers_costs_by_account()
    {
        var r = EliminateTrades([new("A", "B", 100)], [new("A", "B", 100)],
            [new("B", "A", "156", 60), new("B", "A", "642", 40)]);
        Assert.Equal(-100m, r.Deltas["01"]);
        Assert.Equal(-60m, r.Deltas["11"]);
        Assert.Equal(-40m, r.Deltas["26"]);
        Assert.Empty(r.Notes);
    }

    [Fact]
    public void Purchases_capitalised_by_the_buyer_are_not_eliminated()
    {
        var r = EliminateTrades([new("A", "B", 100)], [new("A", "B", 100)], [new("B", "A", "211", 30), new("B", "A", "642", 70)]);
        Assert.Equal((-70m, -70m), (r.Deltas["01"], r.Deltas["26"]));
        Assert.Contains("ghi vào tài sản", r.Notes.Single());
    }

    [Fact]
    public void Apply_recomputes_totals_from_adjusted_detail_lines()
    {
        FsLine[] t = [new("01", "DT", "PC(511)"), new("02", "GT", "PD(521)"), new("10", "DTT", "[01]-[02]"), new("11", "GV", "PD(632)"), new("20", "LNG", "[10]-[11]")];
        var totals = new Dictionary<string, decimal> { ["01"] = 150, ["02"] = 0, ["10"] = 150, ["11"] = 80, ["20"] = 70 };
        var v = Apply(t, totals, new Dictionary<string, decimal> { ["01"] = -100, ["11"] = -100 });
        Assert.Equal((50m, 50m, -20m, 70m), (v["01"], v["10"], v["11"], v["20"]));
    }

    [Fact]
    public void Unrealized_profit_in_inventory_uses_item_margin_and_stock_bought_from_group()
    {
        Consolidation.IntraStock[] stocks =
        [
            new("A", "B", "H1", 100, 10_000_000, 40),   // còn 40 / 100 mua của A → trị giá 4 tr
            new("A", "B", "H2", 10, 5_000_000, 30),     // tồn nhiều hơn số mua của A (mua thêm nơi khác) → tối đa 10 = 5 tr
            new("A", "B", "H3", 10, 1_000_000, 0),      // hết hàng
        ];
        Consolidation.IntraMargin[] margins =
        [
            new("A", "B", "H1", 10_000_000, 7_500_000),  // lãi 25 %
            new("A", "B", "H2", 5_000_000, 4_000_000),   // H2 lãi 20 % (cả cặp: 15/11,5)
        ];
        var u = Assert.Single(Consolidation.UnrealizedInventory(stocks, margins));
        Assert.Equal(("A", "B", 9_000_000m, 1_000_000m + 1_000_000m), u);
        // Không ghép được mặt hàng: dùng tỷ lệ cả cặp (3,5 / 15 = 23,33 %); bán lỗ: không loại trừ.
        var pair = Consolidation.UnrealizedInventory([new("A", "B", "KHAC", 10, 3_000_000, 10)], margins);
        Assert.Equal(700_000m, pair[0].Profit);
        Assert.Equal(0m, Consolidation.UnrealizedInventory([new("A", "B", "H1", 10, 1_000_000, 10)], [new("A", "B", "H1", 100, 120)])[0].Profit);
    }

    [Fact]
    public void Investment_in_group_company_eliminated_against_its_contributed_capital()
    {
        var r = Consolidation.EliminateInvestments([new("ME", "CON", 5_000_000_000, 4_000_000_000, 6_000_000_000)]);
        Assert.Equal(-4_000_000_000m, r.Deltas["251"]);
        Assert.Equal(-4_000_000_000m, r.Deltas["411"]);
        Assert.Contains(r.Notes, n => n.Contains("chênh 1.000.000.000"));
        // Vốn góp không theo dõi theo đối tượng: tối đa tổng vốn góp, ghi chú giả định.
        var t = Consolidation.EliminateInvestments([new("ME", "CON", 3_000_000_000, null, 10_000_000_000)]);
        Assert.Equal(-3_000_000_000m, t.Deltas["411"]);
        Assert.Contains(t.Notes, n => n.Contains("chưa theo dõi theo đối tượng"));
    }

    [Fact]
    public void Intra_group_sale_recorded_as_fixed_asset_removes_revenue_and_seller_cost()
    {
        // A bán cho B 100 tr; B ghi 211 (TSCĐ) 100 tr; lãi gộp của A 30 %.
        var r = Consolidation.EliminateTrades([new("A", "B", 100_000_000)], [new("A", "B", 100_000_000)], [new("B", "A", "211", 100_000_000)],
            (s, b) => s == "A" && b == "B" ? 0.3m : null);
        Assert.Equal(-100_000_000m, r.Deltas["01"]);
        Assert.Equal(-70_000_000m, r.Deltas["11"]);   // lợi nhuận hợp nhất giảm 30 tr = lãi nội bộ (trừ vào nguyên giá ở B01)
        Assert.DoesNotContain(r.Notes, n => n.Contains("chưa loại trừ"));
        // Không có tỷ lệ lãi: như trước (ghi chú chưa loại trừ).
        var old = Consolidation.EliminateTrades([new("A", "B", 100_000_000)], [new("A", "B", 100_000_000)], [new("B", "A", "211", 100_000_000)]);
        Assert.False(old.Deltas.ContainsKey("01"));
        Assert.Contains(old.Notes, n => n.Contains("chưa loại trừ"));
        Assert.True(Consolidation.IsSum("[50]+[60]+[61]"));
        Assert.False(Consolidation.IsSum("CFO(511,131)"));
    }

    [Fact]
    public void Unrealized_profit_in_assets_uses_item_margin_then_pair()
    {
        IntraMargin[] m = [new("A", "B", "MAY", 200, 150), new("A", "B", "HANG", 50, 30)];
        var r = Assert.Single(UnrealizedAssets([new("A", "B", "MAY", 200), new("A", "B", "XE", 100)], m));
        Assert.Equal(("A", "B", 300m, 50m + 28m), r);   // MAY 25 %; XE không có giá bán riêng → cả cặp 70 / 250 = 28 %
    }
}
