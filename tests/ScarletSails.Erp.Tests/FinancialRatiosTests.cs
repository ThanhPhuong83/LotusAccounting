using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

/// <summary>Chỉ số phân tích báo cáo tài chính từ chỉ tiêu B01 / B02.</summary>
public class FinancialRatiosTests
{
    private static Dictionary<string, decimal> D(params (string K, decimal V)[] x) => x.ToDictionary(a => a.K, a => a.V);

    [Fact]
    public void Ratios_from_statement_codes()
    {
        var end = D(("100", 600), ("110", 100), ("130", 200), ("140", 150), ("270", 1000), ("300", 400), ("310", 300), ("400", 600), ("440", 1000));
        var start = D(("130", 100), ("140", 50), ("270", 800), ("400", 400));
        var pl = D(("10", 1200), ("11", 800), ("20", 400), ("30", 150), ("60", 120));
        var r = FinancialRatios.Compute(end, start, pl, 360).ToDictionary(x => x.Def.Code, x => x.Value);
        Assert.Equal(2m, r["current"]);
        Assert.Equal(1.5m, r["quick"]);
        Assert.Equal(40m, r["debt_assets"]);
        Assert.Equal(33.33m, r["gross_margin"]);
        Assert.Equal(13.33m, r["roa"]);          // 120 / 900
        Assert.Equal(24m, r["roe"]);             // 120 / 500
        Assert.Equal(8m, r["inventory_turnover"]);   // 800 / 100
        Assert.Equal(45m, r["inventory_days"]);
        Assert.Equal(8m, r["receivable_turnover"]);  // 1200 / 150
        Assert.Equal(45m, r["receivable_days"]);
    }

    [Fact]
    public void Zero_denominator_gives_no_value()
    {
        var r = FinancialRatios.Compute(D(), D(), D(), 30);
        Assert.All(r, x => Assert.Null(x.Value));
        Assert.Equal(FinancialRatios.All.Length, r.Count);
    }

    [Fact]
    public void New_ratios_payables_working_capital_interest_long_debt()
    {
        var end = D(("100", 600), ("270", 1000), ("311", 120), ("330", 200), ("300", 400), ("400", 600));
        var start = D(("100", 400), ("311", 80));
        var pl = D(("10", 1500), ("11", 800), ("23", 50), ("50", 150));
        var r = FinancialRatios.Compute(end, start, pl, 360).ToDictionary(x => x.Def.Code, x => x.Value);
        Assert.Equal(20m, r["long_debt_assets"]);
        Assert.Equal(66.67m, r["debt_equity"]);        // % theo mẫu
        Assert.Equal(4m, r["interest_coverage"]);      // (150 + 50) / 50
        Assert.Equal(8m, r["payable_turnover"]);       // 800 / 100
        Assert.Equal(45m, r["payable_days"]);
        Assert.Equal(3m, r["working_capital_turnover"]); // 1500 / 500
        Assert.Equal(120m, r["working_capital_days"]);
        Assert.Equal(22, FinancialRatios.All.Length);
    }

    [Fact]
    public void Assess_trend_standard_and_previous_period()
    {
        var turn = FinancialRatios.All.First(d => d.Code == "receivable_turnover");   // ≥ 8 / năm
        Assert.Equal("ok", FinancialRatios.Assess(turn, 0.8m, 8, null, 30));          // 0,8 × 365/30 = 9,7
        Assert.Equal("low", FinancialRatios.Assess(turn, 0.5m, 8, null, 30));
        var debt = FinancialRatios.All.First(d => d.Code == "debt_assets");
        Assert.Equal("low", FinancialRatios.Assess(debt, 14, 20, 60, 30));
        Assert.Equal("high", FinancialRatios.Assess(debt, 61, 20, 60, 30));
        Assert.Null(FinancialRatios.Assess(debt, null, 20, 60, 30));
        Assert.Null(FinancialRatios.Assess(debt, 10, null, null, 30));
        Assert.Equal("up", FinancialRatios.Trend(2, 1));
        Assert.Equal("same", FinancialRatios.Trend(1, 1));
        Assert.Null(FinancialRatios.Trend(null, 1));
        Assert.Equal("20 ≤ H ≤ 60", FinancialRatios.StandardLabel(20, 60));
        Assert.Equal("H ≥ 0,5", FinancialRatios.StandardLabel(0.5m, null));
        Assert.Equal("H ≤ 45", FinancialRatios.StandardLabel(null, 45));
        Assert.Equal((new DateTime(2026, 11, 1), new DateTime(2026, 11, 30)), FinancialRatios.PreviousPeriod(new DateTime(2026, 12, 1), new DateTime(2026, 12, 31)));
        Assert.Equal((new DateTime(2026, 7, 1), new DateTime(2026, 9, 30)), FinancialRatios.PreviousPeriod(new DateTime(2026, 10, 1), new DateTime(2026, 12, 31)));
        Assert.Equal((new DateTime(2026, 12, 1), new DateTime(2026, 12, 10)), FinancialRatios.PreviousPeriod(new DateTime(2026, 12, 11), new DateTime(2026, 12, 20)));
    }
}
