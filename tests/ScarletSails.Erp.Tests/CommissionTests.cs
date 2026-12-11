using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

/// <summary>Hoa hồng nhân viên bán hàng (145): chọn chính sách cụ thể nhất, căn cứ doanh thu / lãi gộp, trả lại âm, theo tiền đã thu.</summary>
public class CommissionTests
{
    private static CommissionRule R(int id, decimal rate, int? sp = null, int? group = null, int? item = null, string basis = "revenue", DateTime? from = null, DateTime? to = null)
        => new(id, $"R{id}", sp, group, item, basis, rate, from, to);

    private static CommissionLine L(int sp = 1, int item = 10, int? group = 100, decimal net = 1_000_000, decimal cost = 600_000, int sign = 1, int day = 10)
        => new(1, new DateTime(2026, 3, day), sp, item, group, net, cost, sign);

    private static readonly CommissionRule[] Rules =
    [
        R(1, 2), R(2, 10, group: 100, basis: "gross"), R(3, 3, sp: 2), R(4, 5, sp: 2, item: 10, from: new DateTime(2026, 3, 15)),
    ];

    [Fact]
    public void Most_specific_rule_wins()
    {
        Assert.Equal(2, CommissionRules.Pick(Rules, L(sp: 1))!.Id);                    // nhóm hàng (1) > chung (0)
        Assert.Equal(1, CommissionRules.Pick(Rules, L(sp: 1, group: 200))!.Id);
        Assert.Equal(3, CommissionRules.Pick(Rules, L(sp: 2))!.Id);                    // NV (4) > nhóm (1); R4 chưa hiệu lực
        Assert.Equal(4, CommissionRules.Pick(Rules, L(sp: 2, day: 20))!.Id);           // NV + mặt hàng (6)
        Assert.Null(CommissionRules.Pick([R(9, 1, from: new DateTime(2026, 4, 1))], L()));
        Assert.Null(CommissionRules.Pick([R(9, 1, to: new DateTime(2026, 3, 1))], L()));
    }

    [Fact]
    public void Amount_by_basis_and_sign()
    {
        Assert.Equal(40_000m, CommissionRules.Amount(R(2, 10, basis: "gross"), L()));
        Assert.Equal(20_000m, CommissionRules.Amount(R(1, 2), L()));
        Assert.Equal(-20_000m, CommissionRules.Amount(R(1, 2), L(sign: -1)));
        Assert.Equal(-4_000m, CommissionRules.Amount(R(2, 10, basis: "gross"), L(net: 560_000)));   // bán lỗ → hoa hồng lãi gộp âm
        Assert.Equal(333m, CommissionRules.Amount(R(1, 1.5m), L(net: 22_222)));
    }

    [Fact]
    public void Earned_by_collected_ratio()
    {
        Assert.Equal(40_000m, CommissionRules.Earned(80_000, 0.5m));
        Assert.Equal(80_000m, CommissionRules.Earned(80_000, 1.2m));
        Assert.Equal(0m, CommissionRules.Earned(80_000, 0));
    }
}
