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

    // A bán máy cho B giá 1.200 (giá vốn 900 → lãi 25 %): lãi nội bộ 300; B ghi hai tài sản từ chứng từ 7: TS1 nguyên giá 800, TS2 400.
    private static readonly IntraMargin[] AssetMargin = [new("A", "B", "MAY", 1200, 900)];
    private static readonly AssetPurchase[] Bought = [new(7, "A", "B", "MAY", "211", 1200)];

    [Fact]
    public void Asset_profit_is_split_by_linked_assets_and_depreciated_in_proportion()
    {
        var r = AssetProfits(Bought, [new(7, "TS1", "2111", 800, 200, false, "6424"), new(7, "TS2", "2111", 400, 0, false, "6274")], AssetMargin);
        Assert.Equal(2, r.Count);
        Assert.Equal(("TS1", 200m, 50m), (r[0].Asset, r[0].Profit, r[0].Depreciated));   // 300 × 800 / 1.200; đã khấu hao 200 / 800 = 1/4
        Assert.Equal(("TS2", 100m, 0m), (r[1].Asset, r[1].Profit, r[1].Depreciated));
    }

    [Fact]
    public void Unlinked_asset_profit_has_no_depreciation_and_gets_a_note()
    {
        var r = AssetProfits(Bought, [new(7, "TS1", "2111", 600, 600, false, "6424")], AssetMargin);
        Assert.Equal((150m, 150m), (r[0].Profit, r[0].Depreciated));
        Assert.Equal((null, 150m, 0m), (r[1].Asset, r[1].Profit, r[1].Depreciated));
        var e = EliminateAssetProfits(r);
        Assert.Equal(-300m, e.Deltas["222"]);
        Assert.Equal(150m, e.Deltas["223"]);          // hao mòn luỹ kế (số âm) giảm
        Assert.Equal(-150m, e.Deltas["421b"]);
        Assert.Contains(e.Notes, n => n.Contains("chưa liên kết thẻ tài sản"));
    }

    [Fact]
    public void Disposed_asset_profit_is_realized()
    {
        var r = AssetProfits([new(7, "A", "B", "MAY", "213", 1200)], [new(7, "TS1", "2131", 1200, 300, true, "6424")], AssetMargin);
        Assert.True(Assert.Single(r).Disposed);
        Assert.Empty(EliminateAssetProfits(r).Deltas);
        Assert.Empty(UnrealizedByHolder([], r));
    }

    [Fact]
    public void Depreciation_on_intra_profit_in_period_reduces_expense_line_by_expense_account()
    {
        LinkedAsset[] start = [new(7, "TS1", "2111", 800, 200, false, "6424"), new(7, "TS2", "2111", 400, 100, false, "6274")];
        LinkedAsset[] end = [new(7, "TS1", "2111", 800, 400, false, "6424"), new(7, "TS2", "2111", 400, 200, false, "6274")];
        var r = AssetDepreciationInPeriod(AssetProfits(Bought, start, AssetMargin), AssetProfits(Bought, end, AssetMargin));
        Assert.Equal(-50m, r.Deltas["26"]);   // TS1: lãi 200 × (400 − 200) / 800
        Assert.Equal(-25m, r.Deltas["11"]);   // TS2: lãi 100 × (200 − 100) / 400, TK chi phí 627 → giá vốn
    }

    [Fact]
    public void Disposal_in_period_releases_remaining_profit_to_other_expenses()
    {
        LinkedAsset[] start = [new(7, "TS1", "2111", 1200, 600, false, "6414")];
        LinkedAsset[] end = [new(7, "TS1", "2111", 1200, 800, true, "6414")];
        var r = AssetDepreciationInPeriod(AssetProfits(Bought, start, AssetMargin), AssetProfits(Bought, end, AssetMargin));
        Assert.Equal(-50m, r.Deltas["25"]);   // 300 × (800 − 600) / 1.200
        Assert.Equal(-100m, r.Deltas["32"]);  // còn 300 − 200 chưa khấu hao
    }

    [Fact]
    public void Deferred_tax_uses_rate_of_the_holder()
    {
        var by = UnrealizedByHolder([("A", "B", 1000m, 100m), ("B", "A", 500m, 0m)],
            AssetProfits(Bought, [new(7, "TS1", "2111", 1200, 600, false, "6424")], AssetMargin));
        Assert.Equal(100m + 150m, by["B"]);
        Assert.False(by.ContainsKey("A"));
        Assert.Equal(50m, DeferredTax(by, c => c == "B" ? 20 : 10));
        Assert.Equal(0m, DeferredTax(new Dictionary<string, decimal> { ["B"] = -10 }, _ => 20));
    }

    // Mẹ M mua 80% công ty con S ngày 15/06/2024 giá 1.000; vốn chủ sở hữu S lúc mua 1.000 → lợi thế thương mại 200, phân bổ 10 năm (120 tháng).
    private static readonly Subsidiary S80 = new("M", "S", 80, new DateTime(2024, 6, 15), 1_000, 1_000, 10);

    [Fact]
    public void Goodwill_amortizes_monthly_from_month_after_acquisition()
    {
        Assert.Equal(200, GoodwillOf(S80));
        Assert.Equal(0, Amortized(200, S80.Acquired, 10, new DateTime(2024, 6, 30)));
        Assert.Equal(10, Amortized(200, S80.Acquired, 10, new DateTime(2024, 12, 31)));   // 6 tháng / 120 × 200
        Assert.Equal(200, Amortized(200, S80.Acquired, 10, new DateTime(2040, 1, 1)));
    }

    [Fact]
    public void Subsidiary_elimination_balances_and_splits_parent_share_nci_goodwill()
    {
        // S cuối 2025: vốn góp 1.000, LNST các năm trước 200, năm nay 100 → vốn chủ sở hữu 1.300; cuối 2024 là 1.200.
        var now = new Dictionary<string, decimal> { ["411"] = 1_000, ["421a"] = 200, ["421b"] = 100, ["400"] = 1_300 };
        var r = EliminateSubsidiary(S80, now, 1_200, new DateTime(2025, 12, 31));
        Assert.Equal(-1_000, r.Deltas["251"]);
        Assert.Equal(-1_000, r.Deltas["411"]);
        Assert.Equal(260, r.Deltas["429"]);                                   // 20% × 1.300
        // Lợi thế thương mại 200, phân bổ đến 31/12/2025: 18 tháng = 30 (năm trước 10, năm nay 20).
        Assert.Equal(170, r.Deltas["269"]);
        Assert.Equal(-200 + (960 - 800) - 10, r.Deltas["421a"]);              // bỏ 421a của S; phần mẹ 80% × (1.200 − 1.000); phân bổ năm trước
        Assert.Equal(-100 + (1_040 - 960) - 20, r.Deltas["421b"]);
        var assets = r.Deltas.GetValueOrDefault("251") + r.Deltas.GetValueOrDefault("269");
        var equity = EquityLines.Sum(l => r.Deltas.GetValueOrDefault(l)) + r.Deltas["429"];
        Assert.Equal(assets, equity);                                          // B01 vẫn cân
    }

    [Fact]
    public void Bargain_purchase_gain_and_period_nci()
    {
        var cheap = S80 with { Cost = 700, Acquired = new DateTime(2025, 3, 1) };   // phần sở hữu 800 → lãi mua rẻ 100 năm 2025
        var r = EliminateSubsidiary(cheap, new Dictionary<string, decimal> { ["411"] = 1_000, ["421b"] = 50, ["400"] = 1_050 }, 1_000, new DateTime(2025, 12, 31));
        Assert.False(r.Deltas.ContainsKey("269"));
        Assert.Equal(-50 + (840 - 800) + 100, r.Deltas["421b"]);
        Assert.Equal(r.Deltas["251"], EquityLines.Sum(l => r.Deltas.GetValueOrDefault(l)) + r.Deltas["429"]);
        var p = SubsidiaryPeriod(cheap, 50, new DateTime(2025, 1, 1), new DateTime(2025, 12, 31));
        Assert.Equal(10, p.Deltas["62"]);                                      // 20% LNST công ty con
        Assert.Equal(100, p.Deltas["31"]);
        Assert.Equal(20, SubsidiaryPeriod(S80, 0, new DateTime(2025, 1, 1), new DateTime(2025, 12, 31)).Deltas["26"]);
    }

    [Fact]
    public void Consolidated_template_adds_goodwill_nci_and_parent_profit_lines()
    {
        var b01 = ConsolidatedTemplate(FinancialReports.BalanceSheet);
        Assert.EndsWith("+[269]", b01.Single(l => l.Code == "260").Formula);
        Assert.EndsWith("+[429]", b01.Single(l => l.Code == "410").Formula);
        var b02 = ConsolidatedTemplate(FinancialReports.IncomeStatement);
        Assert.Equal("[60]-[62]", b02.Single(l => l.Code == "61").Formula);
        var v = Apply(b02, new Dictionary<string, decimal> { ["01"] = 100 }, new Dictionary<string, decimal> { ["62"] = 30 });
        Assert.Equal(70, v["61"]);
    }

    [Fact]
    public void Equity_method_adjusts_investment_and_retained_earnings()
    {
        // Liên kết 30%, mua 01/07/2025 khi VCSH 1.000; cuối 2025: 1.100; cuối 2026: 1.300 → 252 +90, 421a +30, 421b +60.
        var a = new Subsidiary("M", "L", 30, new DateTime(2025, 7, 1), 300, 1_000, 10);
        var r = EquityPickup(a, 1_300, 1_100, new DateTime(2026, 12, 31));
        Assert.Equal(90, r.Deltas["252"]);
        Assert.Equal(30, r.Deltas["421a"]);
        Assert.Equal(60, r.Deltas["421b"]);
        Assert.Equal(60, EquityPickupPeriod(a, 200).Deltas["24"]);
        var b02 = ConsolidatedTemplate(FinancialReports.IncomeStatement);
        Assert.EndsWith("+[24]", b02.Single(l => l.Code == "30").Formula);
        Assert.Equal(60, Apply(b02, new Dictionary<string, decimal>(), new Dictionary<string, decimal> { ["24"] = 60 })["60"]);
    }

    [Fact]
    public void Multi_level_splits_post_acquisition_share_with_upper_nci()
    {
        // B sở hữu 60% C (mua khi VCSH 300, giá phí 180); A sở hữu 80% B → phần lãi sau ngày mua C (100): B hưởng 60, A hưởng 48, CĐKKS B 12.
        var c = new Subsidiary("B", "C", 60, new DateTime(2026, 1, 1), 180, 300, 10);
        var r = EliminateSubsidiary(c, new Dictionary<string, decimal> { ["411"] = 300, ["421b"] = 100, ["400"] = 400 }, 300, new DateTime(2026, 12, 31), 0.8m);
        Assert.Equal(-100 + 48, r.Deltas["421b"]);
        Assert.Equal(160 + 12, r.Deltas["429"]);
        Assert.Equal(r.Deltas["251"], EquityLines.Sum(l => r.Deltas.GetValueOrDefault(l)) + r.Deltas["429"]);
        Assert.Equal(52, SubsidiaryPeriod(c, 100, new DateTime(2026, 1, 1), new DateTime(2026, 12, 31), 0.8m).Deltas["62"]);
    }

    [Fact]
    public void Step_purchase_moves_difference_to_retained_earnings_and_balances()
    {
        // 60% mua 01/01/2025 giá 600 khi VCSH 1.000 (LTTM 0); 01/07/2026 mua thêm 20% giá 250 (VCSH lúc đó 1.100 → phần tài sản thuần 220, chênh −30).
        var s = new Subsidiary("M", "S", 60, new DateTime(2025, 1, 1), 600, 1_000, 10);
        OwnershipChange[] ch = [new(new DateTime(2026, 7, 1), 80, 250)];
        Assert.Equal(80, PercentAt(s, ch, new DateTime(2026, 12, 31)));
        Assert.Equal(850, CostAt(s, ch, new DateTime(2026, 12, 31)).Cost);
        var now = new Dictionary<string, decimal> { ["411"] = 1_000, ["421a"] = 50, ["421b"] = 150, ["400"] = 1_200 };
        var r = EliminateSubsidiaryStepped(s, ch, now, 1_050, new DateTime(2026, 12, 31), 850, 600);
        Assert.Equal(-850, r.Deltas["251"]);
        Assert.Equal(240, r.Deltas["429"]);                              // 20% × 1.200
        Assert.Equal(-50 + 30, r.Deltas["421a"]);                        // 60% × (1.050 − 1.000)
        Assert.Equal(-150 + 80, r.Deltas["421b"]);                       // 30 (60% × 50) + 80 (80% × 100) − 30 chênh lệch mua thêm
        Assert.Equal(r.Deltas["251"], EquityLines.Sum(l => r.Deltas.GetValueOrDefault(l)) + r.Deltas["429"]);
        var p = SubsidiaryPeriodStepped(s, ch, [(new DateTime(2026, 1, 1), 50m), (new DateTime(2026, 7, 1), 100m)], new DateTime(2026, 1, 1), new DateTime(2026, 12, 31));
        Assert.Equal(20 + 20, p.Deltas["62"]);                           // 40% × 50 + 20% × 100
    }

    [Fact]
    public void Step_disposal_removes_parent_gain_from_profit()
    {
        // 80% giá 800; bán bớt 20% (còn 60%) thu 300 → giá phí phần bán 200, lãi sổ riêng 100 bị loại khỏi doanh thu tài chính.
        var s = new Subsidiary("M", "S", 80, new DateTime(2025, 1, 1), 800, 1_000, 10);
        OwnershipChange[] ch = [new(new DateTime(2026, 5, 1), 60, 300)];
        var (cost, gains) = CostAt(s, ch, new DateTime(2026, 12, 31));
        Assert.Equal(600, cost);
        Assert.Equal((new DateTime(2026, 5, 1), 100m), Assert.Single(gains));
        var p = SubsidiaryPeriodStepped(s, ch, [(new DateTime(2026, 1, 1), 0m), (new DateTime(2026, 5, 1), 0m)], new DateTime(2026, 1, 1), new DateTime(2026, 12, 31));
        Assert.Equal(-100, p.Deltas["21"]);
    }

    [Fact]
    public void Control_loss_keeping_30_percent_becomes_associate()
    {
        // 80% mua 01/2025 giá 800 (VCSH 1.000, không LTTM); VCSH cuối 2025 1.200, ngày thoái vốn 30/06/2026 1.300; bán 50% thu 700, còn 30%.
        var x = new ControlLoss(new DateTime(2026, 6, 30), 80, 30, 700, 1_300, 0);
        Assert.True(RetainedAsAssociate(30));
        Assert.Equal(50, ControlLossGain(x));                            // 700 − 50% × 1.300
        Assert.Equal(390, RetainedCarrying(x));                           // 30% × 1.300
        Assert.Equal(390 + 30, RetainedAt(x, 1_400));                     // + 30% × (1.400 − 1.300)
        // Sổ công ty mẹ: còn giá phí 300 chuyển sang 222; lãi sổ riêng 700 − 500 = 200.
        // B01 31/12/2026: 421a = 80% × 1.200 − 800 = 160 (đã hợp nhất đến cuối 2025); tổng chênh lệch 420 − 300 = 120 → 421b −40.
        var b = ControlLossBalance("M", "S", x, new Dictionary<string, decimal> { ["252"] = 300 }, 420, 160);
        Assert.Equal(120, b.Deltas["252"]);
        Assert.Equal(160, b.Deltas["421a"]);
        Assert.Equal(-40, b.Deltas["421b"]);
        Assert.False(b.Deltas.ContainsKey("429"));
        // 421b hợp nhất = 200 (sổ riêng) − 40 = 160 = 80% × 100 (LNST con đến ngày thoái vốn) + 50 (lãi thoái vốn hợp nhất) + 30% × 100 (liên kết sau đó).
        var p = ControlLossPeriod("M", "S", x, lossInPeriod: true, separateGain: 200, profitAfter: 100);
        Assert.Equal(-200 + 50, p.Deltas["21"]);
        Assert.Equal(30, p.Deltas["24"]);
    }

    [Fact]
    public void Associate_unrealized_profit_reduces_investment_and_share_of_profit()
    {
        var a = new Subsidiary("M", "L", 30, new DateTime(2025, 1, 1), 300, 1_000, 10);
        // Lãi chưa thực hiện cuối năm trước 10, nay 20 → phần nhà đầu tư 3 (421a) và 3 (421b), đầu tư −6.
        AssociateProfit[] P(decimal v) => v == 0 ? [] : [new(false, v, 0)];
        var b = AssociateUnrealized(a, P(20), P(10));
        Assert.Equal(-6, b.Deltas["252"]);
        Assert.Equal(-3, b.Deltas["421a"]);
        Assert.Equal(-3, b.Deltas["421b"]);
        Assert.Equal(-3, AssociateUnrealizedPeriod(a, P(20), P(10)).Deltas["24"]);
        Assert.Equal(3, AssociateUnrealizedPeriod(a, P(0), P(10)).Deltas["24"]);   // hàng đã bán ra ngoài: lãi thực hiện
        Assert.Empty(AssociateUnrealized(a, P(0), P(0)).Deltas);
    }

    [Fact]
    public void Associate_unrealized_profit_downstream_deferred_tax_upstream_after_tax()
    {
        var a = new Subsidiary("M", "L", 30, new DateTime(2025, 1, 1), 300_000_000, 1_000_000_000, 10);
        // Nay: nhóm bán L còn lãi 20 tr (thuế suất M 20 %), L bán nhóm còn lãi 10 tr (thuế suất L 15 %); cuối năm trước: nhóm bán L 10 tr.
        AssociateProfit[] now = [new(false, 20_000_000, 20), new(true, 10_000_000, 15)];
        AssociateProfit[] prev = [new(false, 10_000_000, 20)];
        // Chiều xuôi: loại 6 tr trước thuế, thuế hoãn lại 1,2 tr; chiều ngược: 3 tr × (1 − 15 %) = 2,55 tr, không thuế hoãn lại.
        Assert.Equal((8_550_000m, 1_200_000m), AssociateShare(a, now));
        var b = AssociateUnrealized(a, now, prev);
        Assert.Equal(-8_550_000, b.Deltas["252"]);
        Assert.Equal(1_200_000, b.Deltas["262"]);
        Assert.Equal(-2_400_000, b.Deltas["421a"]);
        Assert.Equal(-4_950_000, b.Deltas["421b"]);
        Assert.Equal(b.Deltas["252"] + b.Deltas["262"], b.Deltas["421a"] + b.Deltas["421b"]);   // B01 vẫn cân
        var p = AssociateUnrealizedPeriod(a, now, prev);
        Assert.Equal(-5_550_000, p.Deltas["24"]);
        Assert.Equal(-600_000, p.Deltas["52"]);
    }

    [Fact]
    public void Control_loss_with_goodwill_and_small_stake_or_full_sale()
    {
        // Trước thoái vốn 60%, LTTM còn 120; còn giữ 10% → đầu tư khác: phần còn giữ = 10% × 1.000 + 120 × 10/60 = 120, không cộng lãi sau đó.
        var x = new ControlLoss(new DateTime(2026, 3, 31), 60, 10, 650, 1_000, 120);
        Assert.False(RetainedAsAssociate(10));
        Assert.Equal(120, RetainedCarrying(x));
        Assert.Equal(120, RetainedAt(x, 5_000));
        Assert.Equal(650 - 500 - 100, ControlLossGain(x));               // bán 50% tài sản thuần + 5/6 LTTM
        var b = ControlLossBalance("M", "S", x, new Dictionary<string, decimal> { ["251"] = 100 }, 120, 0);
        Assert.Equal(-100, b.Deltas["251"]);
        Assert.Equal(120, b.Deltas["253"]);
        Assert.Empty(ControlLossPeriod("M", "S", x, false, 0, 999).Deltas);   // kỳ sau, không phải liên kết: không có gì
        // Bán hết (còn 0): lãi = tiền thu − toàn bộ phần tài sản thuần − LTTM; lỗ ghi chi phí tài chính.
        var all = new ControlLoss(new DateTime(2026, 3, 31), 60, 0, 500, 1_000, 120);
        Assert.Equal(0, RetainedCarrying(all));
        var pa = ControlLossPeriod("M", "S", all, true, -20, 0);
        Assert.Equal(-220, ControlLossGain(all));
        Assert.Equal(-20 + 220, pa.Deltas["22"]);
    }
}
