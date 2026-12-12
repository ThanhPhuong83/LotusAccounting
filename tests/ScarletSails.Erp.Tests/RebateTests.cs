using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Tests;

/// <summary>Chiết khấu thương mại theo doanh số (157): bậc thang, cách áp bậc, chia bảng kê, kỳ quyết toán.</summary>
public class RebateTests
{
    private static RebateTerms T(string basis, string method, string value, params (decimal T, decimal V)[] tiers)
        => new(basis, method, value, tiers.Select(x => new RebateTier(x.T, x.V)).ToList());

    [Fact]
    public void All_method_applies_reached_tier_to_whole_basis()
    {
        var t = T("amount", "all", "percent", (100_000_000, 1), (500_000_000, 2), (1_000_000_000, 3));
        var r = Atp(t, 650_000_000);
        Assert.Equal(500_000_000m, r.TierThreshold);
        Assert.Equal(13_000_000m, r.Rebate);
        Assert.Equal(1_000_000_000m, r.NextThreshold);
        var none = Atp(t, 99_999_999);
        Assert.Null(none.TierThreshold);
        Assert.Equal(0m, none.Rebate);
        Assert.Equal(100_000_000m, none.NextThreshold);
        Assert.Equal(0m, Atp(t, -5).Rebate);
    }

    private static RebateResult Atp(RebateTerms t, decimal amount, decimal qty = 0) => Rebate.Compute(t, amount, qty);

    [Fact]
    public void Step_method_is_progressive()
    {
        // 0–100tr: 0%; 100–500tr: 1%; trên 500tr: 2% → 650tr: 4tr + 3tr = 7tr.
        var t = T("amount", "step", "percent", (100_000_000, 1), (500_000_000, 2));
        Assert.Equal(7_000_000m, Atp(t, 650_000_000).Rebate);
        Assert.Equal(1_000_000m, Atp(t, 200_000_000).Rebate);
        // Số lượng, tiền / đơn vị: 0–1000: 500đ, từ 1000: 800đ → 1500 cái: 500.000 + 400.000.
        var q = T("quantity", "step", "per_unit", (0, 500), (1000, 800));
        Assert.Equal(900_000m, Atp(q, 123_456_789, 1500).Rebate);
    }

    [Fact]
    public void Quantity_basis_with_percent_lump_and_per_unit()
    {
        Assert.Equal(2_000_000m, Atp(T("quantity", "all", "percent", (1000, 2)), 100_000_000, 1200).Rebate);
        Assert.Equal(5_000_000m, Atp(T("quantity", "all", "lump", (1000, 3_000_000), (2000, 5_000_000)), 1, 2500).Rebate);
        Assert.Equal(1_200_000m, Atp(T("quantity", "all", "per_unit", (1000, 1000)), 0, 1200).Rebate);
        Assert.Equal(1_667m, Atp(T("amount", "all", "percent", (1, 1)), 166_650).Rebate);   // 1.666,5 → làm tròn 1.667
    }

    [Fact]
    public void Invalid_terms_are_rejected()
    {
        Assert.Throws<ErpException>(() => Rebate.Validate(T("amount", "all", "per_unit", (1, 1))));
        Assert.Throws<ErpException>(() => Rebate.Validate(T("amount", "step", "lump", (1, 1))));
        Assert.Throws<ErpException>(() => Rebate.Validate(T("quantity", "step", "percent", (1, 1))));
        Assert.Throws<ErpException>(() => Rebate.Validate(T("amount", "all", "percent", (1, 101))));
        Assert.Throws<ErpException>(() => Rebate.Validate(T("amount", "all", "percent", (1, 1), (1, 2))));
        Assert.Throws<ErpException>(() => Rebate.Validate(T("amount", "all", "percent")));
        Assert.Throws<ErpException>(() => Rebate.Validate(T("amount", "all", "percent", (1.5m, 1))));
    }

    [Fact]
    public void Split_keeps_total_exact()
    {
        Assert.Equal([334m, 333m, 333m], Rebate.Split(1000, [1, 1, 1]));
        Assert.Equal(1000m, Rebate.Split(1000, [3, 7, 11, 13]).Sum());
        Assert.Equal([0m, 0m], Rebate.Split(100, [0, 0]));
    }

    [Fact]
    public void Distribute_lines_and_group_vat()
    {
        // 2 dòng cùng mặt hàng 10%, 1 dòng 8%: chiết khấu 3.000.000 theo doanh số 100tr / 100tr / 100tr.
        var lines = new[]
        {
            new RebateLine(1, 7, 10, 100_000_000, 100_000_000), new RebateLine(2, 7, 10, 100_000_000, 100_000_000),
            new RebateLine(3, 8, 8, 100_000_000, 100_000_000), new RebateLine(4, 8, 8, 5, 0),
        };
        var s = Rebate.Distribute(3_000_000, lines).ToDictionary(x => x.LineId);
        Assert.Equal(3, s.Count);
        Assert.Equal(1_000_000m, s[1].Rebate);
        Assert.Equal(100_000m, s[1].Vat);
        Assert.Equal(200_000m, s[1].Vat + s[2].Vat);
        Assert.Equal(80_000m, s[3].Vat);
        // Không chia vượt giá trị dòng.
        Assert.Throws<ErpException>(() => Rebate.Distribute(500, [new RebateLine(1, 7, 10, 100, 1), new RebateLine(2, 7, 10, 10_000, 1)]));
    }

    [Fact]
    public void Periods_follow_calendar_clipped_to_validity()
    {
        var q = Rebate.Periods(new DateTime(2026, 2, 15), new DateTime(2026, 11, 20), "quarter");
        Assert.Equal(4, q.Count);
        Assert.Equal((new DateTime(2026, 2, 15), new DateTime(2026, 3, 31)), q[0]);
        Assert.Equal((new DateTime(2026, 10, 1), new DateTime(2026, 11, 20)), q[3]);
        Assert.Single(Rebate.Periods(new DateTime(2026, 1, 1), new DateTime(2027, 6, 30), "whole"));
        Assert.Equal(2, Rebate.Periods(new DateTime(2026, 1, 1), new DateTime(2026, 12, 31), "half").Count);
        Assert.Equal(12, Rebate.Periods(new DateTime(2026, 1, 1), new DateTime(2026, 12, 31), "month").Count);
        Assert.Throws<ErpException>(() => Rebate.Periods(new DateTime(2026, 2, 1), new DateTime(2026, 1, 1), "year"));
    }
    [Fact]
    public void Distribute_purchase_groups_vat_by_rate_and_sale_by_job()
    {
        // Bên mua: thuế mỗi thuế suất = làm tròn(tổng × thuế suất) — khớp chứng từ giảm giá hàng mua một khoản / thuế suất.
        var lines = new List<RebateLine> { new(1, 10, 10, 1_000_000, 1), new(2, 11, 10, 1_000_000, 1), new(3, 12, 10, 1_000_000, 1) };
        var buy = Rebate.Distribute(100, lines, byItem: false);
        Assert.Equal(10, buy.Sum(s => s.Vat));                  // round(100 × 10%) một lần
        var sell = Rebate.Distribute(100, lines);
        Assert.Equal(9, sell.Sum(s => s.Vat));                  // từng mặt hàng: round(3,4) + round(3,3) + round(3,3) = 3 + 3 + 3
        // Bên bán tách theo vụ việc: cùng mặt hàng, hai vụ việc → hai nhóm thuế.
        var jobs = Rebate.Distribute(30, [new(1, 10, 10, 100, 1, 7), new(2, 10, 10, 100, 1, 8)]);
        Assert.Equal([7, 8], jobs.Select(s => s.JobId ?? 0).Order().ToArray());
        Assert.All(jobs, s => Assert.Equal(15, s.Rebate));
    }
}
