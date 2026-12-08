using ScarletSails.Erp.Api.Infrastructure;
using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

/// <summary>Giá thành theo vụ việc, dở dang theo NVL trực tiếp.</summary>
public class CostingJobTests
{
    [Fact]
    public void Simple_pool_moves_every_cost_account_into_154()
    {
        CostEntry[] costs = [new("621", null, 600), new("621", 5, 400), new("622", null, 300), new("627", null, 100)];
        CostEntry[] wip = [new("154", null, 200)];
        var r = PeriodEndRules.CostPools(costs, wip, [new CostPoolSpec(null, "manual", 100, 0, 10, null)], false)[0];
        Assert.Equal(200, r.WipOpen);
        Assert.Equal(1400, r.Direct);
        Assert.Equal(1000, r.Material - r.WipOpen);
        Assert.Equal(1500, r.Total); // 200 + 1400 − 100
        Assert.Equal(3, r.Lines.Count);
        Assert.All(r.Lines, l => Assert.Equal("154", l.Debit));
        Assert.All(r.Lines, l => Assert.Null(l.JobId));
    }

    [Fact]
    public void Common_costs_are_shared_by_direct_material_and_keep_each_job_balanced()
    {
        // Vụ việc 1: NVL 600; vụ việc 2: NVL 200; chi phí chung 627 = 100 và 622 không vụ việc = 300.
        CostEntry[] costs = [new("621", 1, 600), new("621", 2, 200), new("622", null, 300), new("627", null, 100)];
        CostPoolSpec[] pools = [new(1, "manual", 0, 0, 10, "A"), new(2, "manual", 0, 0, 5, "B")];
        var r = PeriodEndRules.CostPools(costs, [], pools, true, "621");
        Assert.Equal(300, r[0].Shared); // 400 × 600/800
        Assert.Equal(100, r[1].Shared); // phần còn lại
        Assert.Equal(900, r[0].Total);
        Assert.Equal(300, r[1].Total);
        // Dòng phân bổ chi phí chung: Nợ 154 theo vụ việc nhận, Có TK chi phí theo "không vụ việc" (tách vụ việc bên Có).
        var shared = r[0].Lines.Single(l => l.Credit == "627");
        Assert.Equal(1, shared.JobId);
        Assert.True(shared.CreditJobSplit);
        Assert.Null(shared.CreditJobId);
        // Tổng có từng TK chi phí theo vụ việc gốc khớp số dư → sau kết chuyển các TK 62x về 0 cho mọi vụ việc.
        var all = r.SelectMany(p => p.Lines).ToList();
        foreach (var c in costs)
        {
            var credited = all.Where(l => l.Credit == c.Account && (l.CreditJobSplit ? l.CreditJobId : l.JobId) == c.JobId).Sum(l => l.Amount);
            Assert.Equal(c.Amount, credited);
        }
    }

    [Fact]
    public void Wip_by_direct_material_uses_finished_and_wip_quantities()
    {
        // Dở dang đầu kỳ 100 + NVL 900 = 1.000; hoàn thành quy đổi 80, dở dang 20 → dở dang cuối 200.
        CostEntry[] costs = [new("621", 7, 900), new("622", 7, 500)];
        CostEntry[] wip = [new("154", 7, 100), new("154", null, 999)];
        var r = PeriodEndRules.CostPools(costs, wip, [new CostPoolSpec(7, "material", 0, 20, 80, "X")], true)[0];
        Assert.Equal(100, r.WipOpen);
        Assert.Equal(200, r.WipClosing);
        Assert.Equal(1300, r.Total); // 100 + 1400 − 200
    }

    [Fact]
    public void Common_costs_without_basis_are_rejected()
    {
        CostEntry[] costs = [new("621", 1, 600), new("627", null, 100)];
        Assert.Throws<ErpException>(() => PeriodEndRules.CostPools(costs, [], [new CostPoolSpec(1, "manual", 0, 0, 1, "A")], true, "622"));
    }

    [Fact]
    public void Step_costing_moves_semi_finished_cost_to_next_step()
    {
        // Bước 1 (vụ việc 1): NVL 1.000, nhân công 200; dở dang theo NVL: 20 BTP hoàn thành, 5 dở dang → dở dang 200.
        // Bước 2 (vụ việc 2): nhận BTP 1.000, nhân công 300; không dở dang → giá thành 1.300.
        CostEntry[] costs = [new("621", 1, 1000), new("622", 1, 200), new("622", 2, 300)];
        CostPoolSpec[] pools = [new(1, "material", 0, 5, 20, "B1"), new(2, "material", 0, 0, 20, "B2")];
        var r = PeriodEndRules.CostPools(costs, [], pools, true, "direct", steps: true);
        Assert.Equal(200, r[0].WipClosing);
        Assert.Equal(1000, r[0].TransferOut);
        Assert.Equal(1000, r[1].TransferIn);
        Assert.Equal(1300, r[1].Total);
        Assert.Equal(0, r[1].TransferOut);
        var move = r[0].Lines.Single(l => l.Debit == "154" && l.Credit == "154");
        Assert.Equal((1000m, (int?)2, (int?)1, true), (move.Amount, move.JobId, move.CreditJobId, move.CreditJobSplit));
        // Dòng chuyển 154 → 154 giữa hai vụ việc qua được kiểm tra chứng từ (TK trùng nhưng khác vụ việc).
        Assert.Throws<ErpException>(() => PeriodEndRules.CostPools(costs, [], [pools[0]], true, "direct", steps: true));
    }

    [Fact]
    public void Norm_allocation_splits_by_quantity_times_norm_cost()
    {
        // 10 SP định mức 50 (500) + 20 SP định mức 25 (500) → chia đôi tổng 1.000.
        var a = PeriodEndRules.Allocate(1000, [(10m, 50m), (20m, 25m)]);
        Assert.Equal([500m, 500m], a);
    }
}
