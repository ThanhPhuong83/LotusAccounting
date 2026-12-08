using ScarletSails.Erp.Api.Domain;
using Xunit;
using static ScarletSails.Erp.Api.Domain.VatReductionRules;

namespace ScarletSails.Erp.Tests;

public class VatReductionRulesTests
{
    private static readonly DateTime D = new(2026, 3, 1);

    private static Sale S(string key, decimal? rate, decimal net, long voucher, string? code = null, string name = "Hàng") =>
        new(key, code, name, "Cái", rate, net, rate is null ? 0 : decimal.Round(net * rate.Value / 100, 0), voucher, D);

    [Fact]
    public void Appendix_groups_reduced_rate_sales_by_item_and_nets_returns()
    {
        var lines = Appendix([
            S("i:1", 8, 100_000_000, 1, "A"), S("i:1", 8, 50_000_000, 2, "A"), S("i:1", 8, -20_000_000, 3, "A"),
            S("i:2", 10, 70_000_000, 4, "B"), S("i:3", 0, 30_000_000, 5, "C"), S("i:4", null, 5_000_000, 6, "D"),
            S("m:Phí dịch vụ", 8, 12_345_678, 7),
        ]);
        Assert.Equal(new[] { "i:1", "m:Phí dịch vụ" }, lines.Select(l => l.Key));
        var a = lines[0];
        Assert.Equal((130_000_000m, 10_400_000m, 2_600_000m, 3), (a.Net, a.Vat, a.Reduced, a.Invoices));
        Assert.Equal(246_914m, lines[1].Reduced); // 12.345.678 × 2% = 246.913,56 → 246.914
    }

    [Fact]
    public void Item_fully_returned_in_period_drops_out_of_the_appendix()
    {
        Assert.Empty(Appendix([S("i:1", 8, 10_000_000, 1), S("i:1", 8, -10_000_000, 2)]));
    }

    [Fact]
    public void Item_sold_at_both_eight_and_ten_percent_is_flagged()
    {
        var mixed = MixedRates([S("i:1", 8, 10_000_000, 1, "A"), S("i:1", 10, 5_000_000, 2, "A"), S("i:2", 8, 1_000_000, 3, "B"), S("m:x", 10, 1, 4)]);
        var m = Assert.Single(mixed);
        Assert.Equal(("A", 10_000_000m, 5_000_000m), (m.Code, m.NetReduced, m.NetStandard));
    }

    [Fact]
    public void Vat_differing_from_eight_percent_beyond_rounding_is_a_mismatch()
    {
        Assert.False(VatMismatch(new Line("i:1", "A", "A", null, 100_000_001, 8_000_000, 2_000_000, 1)));
        Assert.True(VatMismatch(new Line("i:1", "A", "A", null, 100_000_000, 10_000_000, 2_000_000, 1)));
        Assert.False(VatMismatch(new Line("m:x", null, "x", null, 0, 80_000, 0, 1))); // chưa nhập giá trị chưa thuế: cảnh báo riêng
    }
}
