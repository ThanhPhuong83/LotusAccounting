using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;
using static ScarletSails.Erp.Api.Domain.Construction;

namespace ScarletSails.Erp.Tests;

/// <summary>Hợp đồng xây dựng theo VAS 15 (168): tỷ lệ hoàn thành 3 phương pháp, luỹ kế / kỳ này, không đáng tin cậy, cảnh báo lỗ dự kiến, bút toán, trình bày.</summary>
public class ConstructionTests
{
    private static Inputs In(string billing = "plan", string method = "cost", bool reliable = true, decimal rev = 1000, decimal cost = 800, decimal incurred = 200,
        decimal excluded = 0, decimal? survey = null, decimal? done = null, decimal? total = null, decimal? recoverable = null, decimal invoiced = 0,
        decimal prevRev = 0, decimal prevCost = 0)
        => new(billing, method, reliable, rev, cost, incurred, excluded, survey, done, total, recoverable, invoiced, prevRev, prevCost);

    [Fact]
    public void Cost_method_uses_incurred_less_excluded_over_total_cost()
    {
        // Đoạn 30a + 31: 240 đã phát sinh, 40 vật liệu chưa lắp đặt → 200 / 800 = 25%.
        var r = Compute(In(incurred: 240, excluded: 40));
        Assert.Equal(25m, r.Percent);
        Assert.Equal(250m, r.CumRevenue);
        Assert.Equal(200m, r.CumCost);
        Assert.Equal(200m, r.ExpectedProfit);
    }

    [Fact]
    public void Survey_and_physical_methods_cap_cost_at_incurred()
    {
        var s = Compute(In(method: "survey", survey: 40, incurred: 300));
        Assert.Equal((40m, 400m, 300m), (s.Percent!.Value, s.CumRevenue, s.CumCost));
        Assert.Contains(s.Warnings, w => w.Contains("lớn hơn chi phí đã phát sinh"));
        var p = Compute(In(method: "physical", done: 30, total: 120, incurred: 500));
        Assert.Equal((25m, 250m, 200m), (p.Percent!.Value, p.CumRevenue, p.CumCost));
    }

    [Fact]
    public void This_period_is_difference_with_previous_cumulative_and_can_be_negative()
    {
        var r = Compute(In(incurred: 400, prevRev: 300, prevCost: 250));
        Assert.Equal((200m, 150m), (r.RevenueThis, r.CostThis));
        var down = Compute(In(rev: 1000, cost: 1000, incurred: 200, prevRev: 300, prevCost: 200));
        Assert.Equal(-100m, down.RevenueThis);
        Assert.Contains(down.Warnings, w => w.Contains("thay đổi ước tính"));
    }

    [Fact]
    public void Volume_billing_takes_revenue_from_invoices()
    {
        var r = Compute(In(billing: "volume", invoiced: 600, incurred: 700));
        Assert.Equal((60m, 600m, 480m), (r.Percent!.Value, r.CumRevenue, r.CumCost));
        Assert.Empty(Entries("volume", 600, 480, "337", "5112", "632", "154").Where(e => e.Credit == "5112"));
    }

    [Fact]
    public void Unreliable_recognises_revenue_up_to_recoverable_cost_without_profit()
    {
        var r = Compute(In(reliable: false, incurred: 300, recoverable: 250));
        Assert.Null(r.Percent);
        Assert.Equal((250m, 300m), (r.CumRevenue, r.CumCost));
        Assert.Contains(r.Warnings, w => w.Contains("đoạn 34"));
        Assert.Throws<ErpException>(() => Compute(In(reliable: false, incurred: 300, recoverable: 301)));
    }

    [Fact]
    public void Cost_overrun_blocks_and_expected_loss_only_warns()
    {
        Assert.Throws<ErpException>(() => Compute(In(incurred: 900)));
        var loss = Compute(In(rev: 1000, cost: 1200, incurred: 300));
        Assert.Equal(-200m, loss.ExpectedProfit);
        Assert.Contains(loss.Warnings, w => w.Contains("lỗ dự kiến 200") && w.Contains("không quy định trích trước"));
        Assert.Throws<ErpException>(() => Compute(In(rev: 0)));
        Assert.Throws<ErpException>(() => Compute(In(incurred: 100, excluded: 120)));
    }

    [Fact]
    public void Entries_and_presentation()
    {
        var e = Entries("plan", 250, 200, "337", "5112", "632", "154");
        Assert.Equal([("337", "5112", 250m), ("632", "154", 200m)], e.Select(x => (x.Debit, x.Credit, x.Amount)));
        var neg = Entries("plan", -50, -10, "337", "5112", "632", "154");
        Assert.Equal([("5112", "337", 50m), ("154", "632", 10m)], neg.Select(x => (x.Debit, x.Credit, x.Amount)));
        Assert.Equal((50m, 0m), Progress(250, 200));
        Assert.Equal((0m, 100m), Progress(250, 350));
        Assert.Equal(["621", "622"], Prefixes(" 621, 622,621 "));
    }
}
