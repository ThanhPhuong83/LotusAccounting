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
}
