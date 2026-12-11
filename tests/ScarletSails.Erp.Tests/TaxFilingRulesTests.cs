using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Tests;

public class TaxFilingRulesTests
{
    [Fact]
    public void Range_and_previous_period()
    {
        Assert.Equal((new DateTime(2026, 2, 1), new DateTime(2026, 2, 28)), TaxFilingRules.Range("M", 2026, 2));
        Assert.Equal((new DateTime(2026, 10, 1), new DateTime(2026, 12, 31)), TaxFilingRules.Range("Q", 2026, 4));
        Assert.Throws<ErpException>(() => TaxFilingRules.Range("Q", 2026, 5));
        Assert.Throws<ErpException>(() => TaxFilingRules.Range("Y", 2026, 1));
        Assert.Equal((2025, 12), TaxFilingRules.Previous("M", 2026, 1));
        Assert.Equal((2025, 4), TaxFilingRules.Previous("Q", 2026, 1));
        Assert.Equal((2026, 2), TaxFilingRules.Previous("Q", 2026, 3));
        Assert.Equal("Quý 3 năm 2026", TaxFilingRules.Label("Q", 2026, 3));
        Assert.Equal("Bổ sung lần 2", TaxFilingRules.VersionLabel(2));
    }

    [Fact]
    public void Diff_lists_changed_indicators_only()
    {
        var a = new Dictionary<string, decimal> { ["22"] = 0, ["40"] = 5_000, ["43"] = 0, ["x"] = 1 };
        var b = new Dictionary<string, decimal> { ["22"] = 0, ["40"] = 3_000, ["43"] = 100 };
        var d = TaxFilingRules.Diff(a, b);
        Assert.Equal(["40", "43", "x"], d.Select(x => x.Key));
        Assert.Equal(-2_000, d[0].Difference);
        Assert.Equal(-1, d[2].Difference);
        Assert.Empty(TaxFilingRules.Diff(a, a));
    }

    [Fact]
    public void Filing_date_rules()
    {
        Assert.Throws<ErpException>(() => TaxFilingRules.EnsureFiling(new DateTime(2020, 3, 30), new DateTime(2020, 3, 31), null));
        Assert.Throws<ErpException>(() => TaxFilingRules.EnsureFiling(new DateTime(2020, 3, 31), new DateTime(2020, 3, 31), null));
        Assert.Throws<ErpException>(() => TaxFilingRules.EnsureFiling(DateTime.Today.AddDays(1), new DateTime(2020, 3, 31), null));
        TaxFilingRules.EnsureFiling(new DateTime(2020, 4, 20), new DateTime(2020, 3, 31), "11320200000123456");
    }
}
