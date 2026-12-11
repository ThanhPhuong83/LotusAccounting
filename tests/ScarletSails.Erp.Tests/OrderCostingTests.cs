using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

public class OrderCostingTests
{
    [Fact]
    public void JobCode_uses_order_no_then_suffix()
    {
        Assert.Equal("SO2612-0001", OrderCosting.JobCode(" SO2612-0001 ", new HashSet<string>()));
        Assert.Equal("SO1-2", OrderCosting.JobCode("SO1", new HashSet<string> { "SO1" }));
        Assert.Equal("SO1-3", OrderCosting.JobCode("SO1", new HashSet<string> { "SO1", "SO1-2" }));
        var longNo = new string('A', 30);
        var code = OrderCosting.JobCode(longNo, new HashSet<string> { longNo });
        Assert.Equal(30, code.Length);
        Assert.EndsWith("-2", code);
    }

    [Fact]
    public void JobName_includes_partner_and_is_capped()
    {
        Assert.Equal("Đơn hàng SO1 – Công ty A (Bàn ghế)", OrderCosting.JobName("SO1", "Công ty A", " Bàn ghế "));
        Assert.Equal("Đơn hàng SO1 – Công ty A", OrderCosting.JobName("SO1", "Công ty A", null));
        Assert.Equal(250, OrderCosting.JobName("SO1", "B", new string('x', 400)).Length);
    }

    [Fact]
    public void Summarize_counts_shared_allocation_and_output_without_double_counting()
    {
        var moves = new List<JobMove>
        {
            new("621", "152", 1_000_000, 0),        // xuất NVL cho đơn
            new("621", "152", 0, 100_000),          // nhập lại NVL thừa
            new("622", "334", 400_000, 0),          // lương trực tiếp
            new("154", "621", 900_000, 0),          // kết chuyển 621 → 154 cùng đơn
            new("621", "154", 0, 900_000),
            new("154", "622", 400_000, 0),
            new("622", "154", 0, 400_000),
            new("154", "627", 250_000, 0),          // chi phí chung phân bổ (bên Có không thuộc đơn)
            new("154", "155", 0, 1_300_000),        // nhập kho thành phẩm
            new("511", "131", 0, 2_000_000),
            new("521", "131", 100_000, 0),
            new("632", "155", 1_000_000, 0),
        };
        var s = OrderCosting.Summarize(moves, 50_000);
        Assert.Equal(300_000m, s.Wip);                 // 50k + 900k + 400k + 250k − 1.300k
        Assert.Equal(1_300_000m, s.Output);
        Assert.Equal(1_600_000m, s.Incurred);          // 50k đầu kỳ + 900k NVL thuần + 400k + 250k
        Assert.Equal(1_900_000m, s.Revenue);
        Assert.Equal(1_000_000m, s.Cogs);
        Assert.Equal(900_000m, s.Gross);
        Assert.Equal(47.4m, s.Margin);
    }

    [Fact]
    public void Summarize_project_style_transfer_to_cogs_is_output()
    {
        var s = OrderCosting.Summarize([new("154", "331", 500_000, 0), new("154", "632", 0, 300_000), new("632", "154", 300_000, 0)], 0);
        Assert.Equal(200_000m, s.Wip);
        Assert.Equal(300_000m, s.Output);
        Assert.Equal(500_000m, s.Incurred);
        Assert.Null(s.Margin);
    }

    private static CostingSignals Sig(int jobs = 0, int orders = 0, int contracts = 0, decimal direct = 0, decimal shared = 0, decimal material = 0,
        decimal labor = 0, int products = 1, int perJob = 1, bool semi = false, string? prev = null, string? prevAlloc = null)
        => new(jobs, orders, contracts, direct, shared, material, labor, products, perJob, semi, prev, prevAlloc, null);

    [Fact]
    public void Suggest_simple_when_costs_have_no_jobs()
    {
        var s = CostingAdvisor.Suggest(Sig(shared: 1_000, material: 800, labor: 200));
        Assert.Equal("simple", s.Mode);
        Assert.Equal("material", s.WipMethod);     // NVL 80%
        Assert.Equal("direct", s.SharedBasis);
        Assert.Empty(s.Warnings);
    }

    [Fact]
    public void Suggest_job_for_sales_orders_with_shared_basis()
    {
        var s = CostingAdvisor.Suggest(Sig(jobs: 3, orders: 2, direct: 600, shared: 400, material: 500, labor: 300, products: 4, perJob: 1));
        Assert.Equal("job", s.Mode);
        Assert.Equal("manual", s.WipMethod);       // NVL 50%
        Assert.Equal("621", s.SharedBasis);        // NVL ≥ nhân công và ≥ 50%
        Assert.Contains(s.Reasons, r => r.Contains("2 đơn đặt hàng"));
    }

    [Fact]
    public void Suggest_job_prefers_labor_basis_and_warns_on_large_shared_cost()
    {
        var s = CostingAdvisor.Suggest(Sig(jobs: 2, contracts: 1, direct: 300, shared: 700, material: 200, labor: 600));
        Assert.Equal("job", s.Mode);
        Assert.Equal("622", s.SharedBasis);
        Assert.Contains(s.Warnings, w => w.Contains("lớn hơn chi phí trực tiếp"));
    }

    [Fact]
    public void Suggest_simple_when_jobs_cover_little_cost_and_no_orders()
    {
        Assert.Equal("simple", CostingAdvisor.Suggest(Sig(jobs: 1, direct: 100, shared: 900, material: 500)).Mode);
    }

    [Fact]
    public void Suggest_step_for_semi_finished_flow_and_keeps_norm()
    {
        var s = CostingAdvisor.Suggest(Sig(jobs: 2, direct: 1_000, material: 900, products: 2, perJob: 2, semi: true, prev: "job", prevAlloc: "norm"));
        Assert.Equal("step", s.Mode);
        Assert.Equal("norm", s.AllocMethod);
        Assert.Contains(s.Warnings, w => w.Contains("nhất quán"));
    }

    [Fact]
    public void Suggest_coefficient_for_many_products_and_warns_without_completions()
    {
        Assert.Equal("coefficient", CostingAdvisor.Suggest(Sig(shared: 100, products: 3, perJob: 3)).AllocMethod);
        Assert.Contains(CostingAdvisor.Suggest(Sig(shared: 100, products: 0, perJob: 0)).Warnings, w => w.Contains("chưa báo hoàn thành"));
    }

    [Fact]
    public void Suggest_keeps_previous_method_when_month_has_no_production_data()
    {
        var s = CostingAdvisor.Suggest(new CostingSignals(0, 0, 0, 0, 0, 0, 0, 0, 0, false, "step", "norm", "material"));
        Assert.Equal(("step", "norm", "material"), (s.Mode, s.AllocMethod, s.WipMethod));
        Assert.Empty(s.Warnings);
        Assert.Equal("simple", CostingAdvisor.Suggest(new CostingSignals(0, 0, 0, 0, 0, 0, 0, 0, 0, false, null, null, null)).Mode);
    }
}
