using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

/// <summary>Phân bổ thuế đầu vào dùng chung, chỉ tiêu khai thêm của tờ khai 01/GTGT (244).</summary>
public class VatAllocationTests
{
    [Fact]
    public void Undeclared_revenue_counts_in_numerator_from_effective_date()
    {
        // 200 thuế dùng chung; doanh thu 500 chịu thuế, 300 không phải kê khai, 200 không chịu thuế.
        Assert.Equal(160, VatAllocationRules.Allocate(0, 200, 0, 500, 200, 300, new DateTime(2026, 7, 31)).SharedDeductible);
        Assert.Equal(100, VatAllocationRules.Allocate(0, 200, 0, 500, 200, 300, new DateTime(2026, 5, 31)).SharedDeductible);
    }

    [Fact]
    public void Not_deductible_is_exclusive_plus_ineligible_plus_rest_of_shared()
    {
        var a = VatAllocationRules.Allocate(10, 100, 5, 750, 250, 0, new DateTime(2026, 8, 31));
        Assert.Equal(0.75m, a.Ratio);
        Assert.Equal(40, a.NotDeductible);
        var none = VatAllocationRules.Allocate(0, 100, 0, 0, 0, 0, new DateTime(2026, 8, 31));
        Assert.Null(none.Ratio);
        Assert.Equal((0m, true), (none.NotDeductible, none.Pending));
        // Kỳ không có doanh thu: dùng tỷ lệ kế toán ghi; kỳ có doanh thu thì bỏ qua tỷ lệ ghi tay.
        var plan = VatAllocationRules.Allocate(0, 100, 0, 0, 0, 0, new DateTime(2026, 8, 31), 0.6m);
        Assert.Equal((40m, false, 0.6m), (plan.NotDeductible, plan.Pending, plan.Manual));
        var real = VatAllocationRules.Allocate(0, 100, 0, 750, 250, 0, new DateTime(2026, 8, 31), 0.6m);
        Assert.Equal((25m, null), (real.NotDeductible, real.Manual));
        Assert.False(VatAllocationRules.Allocate(5, 0, 0, 0, 0, 0, new DateTime(2026, 8, 31)).Pending);
    }

    private static Dictionary<string, decimal> R(decimal carry, decimal input, decimal output, params (string, decimal)[] adj)
        => PeriodEndRules.VatReturn(carry, input * 10, input, [(10m, output * 10, output), (null, 70, 0)], new VatExtras(0, 30, adj.ToDictionary(x => x.Item1, x => x.Item2)));

    [Fact]
    public void Prior_period_adjustments_follow_formula_40a()
    {
        var r = R(100, 0, 120, ("37", 50), ("38", 20), ("39a", 10));
        Assert.Equal(40, r["40a"]);   // 120 − 100 + 50 − 20 − 10
        Assert.Equal((1200 + 30, 1200 + 30 + 70), (r["27"], r["34"]));
        var b = R(100, 0, 120, ("40b", 999));
        Assert.Equal((20, 0), (b["40b"], b["40"]));
        var c = R(100, 0, 20, ("42", 30), ("34a", 5), ("32b", 4));
        Assert.Equal((80, 30, 50), (c["41"], c["42"], c["43"]));
        Assert.Equal((226, 301), (c["27"], c["34"]));
    }
}
