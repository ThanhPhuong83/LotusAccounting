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
}
