using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;
using Xunit;
using R = ScarletSails.Erp.Api.Domain.ExciseDeductionRules;

namespace ScarletSails.Erp.Tests;

public class ExciseDeductionTests
{
    private static DateTime D(int m, int d) => new(2026, m, d);
    private static (DateTime, DateTime) Month(int m) => (D(m, 1), D(m, 1).AddMonths(1).AddDays(-1));

    private static R.Result Run(IEnumerable<R.Receipt> receipts, IEnumerable<R.Use> uses, int month)
    {
        var (from, to) = Month(month);
        return R.Compute(receipts, uses, from, to);
    }

    [Fact]
    public void Material_excise_follows_fifo_receipts_and_only_taxed_sales_are_deducted()
    {
        // Tồn đầu kỳ 100 (không có TTĐB), mua 02/2026 1.000 đơn vị TTĐB 1.000.000 (1.000 / đơn vị).
        R.Receipt[] rec = [new(1, new DateTime(2025, 12, 31), 100, 0), new(1, D(2, 1), 1000, 1_000_000)];
        R.Use[] uses =
        [
            new(1, 10, D(1, 15), 100, true),     // tháng 1 dùng hết tồn đầu kỳ → không khấu trừ
            new(1, 10, D(2, 20), 300, true),
            new(1, 10, D(3, 5), 500, true),
            new(1, 10, D(3, 6), 100, false),     // xuất khẩu: dùng nguyên liệu nhưng không được khấu trừ
        ];
        Assert.Equal(0, Run(rec, uses, 1).Total);
        Assert.Equal(300_000, Run(rec, uses, 2).Total);
        var mar = Run(rec, uses, 3);
        var m = Assert.Single(mar.Materials);
        Assert.Equal(500_000, mar.Total);
        Assert.Equal(500_000, mar.ByProduct[10]);
        Assert.Equal((600m, 500m, 600m), (m.UsedQty, m.TaxedQty, m.CoveredQty));
        Assert.Equal((100m, 100_000m, 0m), (m.RemainingQty, m.RemainingExcise, m.Shortfall));
    }

    [Fact]
    public void Earlier_month_uses_only_receipts_up_to_that_month_and_shortfall_is_lost()
    {
        R.Receipt[] rec = [new(1, D(3, 10), 100, 500_000)];
        R.Use[] uses = [new(1, 10, D(2, 20), 50, true), new(1, 10, D(3, 25), 80, true)];
        // Tháng 2 chưa có lần nhập nào có TTĐB → không có dòng nguyên liệu.
        var feb = Run(rec, uses, 2);
        Assert.Equal(0, feb.Total);
        Assert.Empty(feb.Materials);
        // Tháng 3: 50 của tháng 2 không lấy hàng nhập tháng 3 → 80 × 5.000.
        Assert.Equal(400_000, Run(rec, uses, 3).Total);
        // Dùng nhiều hơn số đã nhập trong kỳ: phần thiếu báo riêng.
        var over = Run(rec, [new(1, 10, D(3, 25), 130, true)], 3);
        Assert.Equal((500_000m, 30m), (over.Total, over.Materials[0].Shortfall));
    }

    [Fact]
    public void Sales_returns_reduce_use_and_negative_carries_to_next_month()
    {
        R.Receipt[] rec = [new(1, D(1, 1), 1000, 1_000_000)];
        R.Use[] uses =
        [
            new(1, 10, D(3, 2), 100, true), new(1, 10, D(3, 20), -30, true),   // tháng 3: 70
            new(1, 10, D(4, 10), -20, true),                                    // tháng 4: âm → chuyển
            new(1, 10, D(5, 3), 50, true),                                      // tháng 5: 50 − 20 = 30
        ];
        Assert.Equal(70_000, Run(rec, uses, 3).Total);
        Assert.Equal(0, Run(rec, uses, 4).Total);
        Assert.Equal(30_000, Run(rec, uses, 5).Total);
    }

    [Fact]
    public void Shared_material_split_between_products_and_rounding_adds_up()
    {
        R.Receipt[] rec = [new(1, D(1, 1), 1000, 1_000_000)];
        var r = Run(rec, [new(1, 10, D(3, 1), 60, true), new(1, 11, D(3, 2), 40, true)], 3);
        Assert.Equal(100_000, r.Total);
        Assert.Equal((60_000m, 40_000m), (r.ByProduct[10], r.ByProduct[11]));
        // 3 đơn vị TTĐB 1.000, mỗi tháng dùng 1: 333 + 334 + 333 = 1.000.
        R.Receipt[] odd = [new(2, D(1, 1), 3, 1000)];
        R.Use[] each = [new(2, 10, D(1, 5), 1, true), new(2, 10, D(2, 5), 1, true), new(2, 10, D(3, 5), 1, true)];
        Assert.Equal(1000, Run(odd, each, 1).Total + Run(odd, each, 2).Total + Run(odd, each, 3).Total);
        Assert.Equal(0, Run(odd, each, 3).Materials[0].RemainingExcise);
    }

    [Fact]
    public void Domestic_material_excise_is_inside_purchase_price()
    {
        // Mua rượu nguyên liệu của cơ sở sản xuất, giá chưa GTGT 1.500.000, TTĐB 50% đã gồm trong giá: 500.000.
        Assert.Equal((50m, 500_000m), SalesTaxRules.Material("Dòng 1", 1_500_000, 50, null));
        Assert.Equal((50m, 480_000m), SalesTaxRules.Material("Dòng 1", 1_500_000, 50, 480_000));   // ghi tay theo chứng từ
        Assert.Null(SalesTaxRules.Material("Dòng 1", 1_500_000, null, null));
        Assert.Null(SalesTaxRules.Material("Dòng 1", 1_500_000, 0, null));
        Assert.Throws<ErpException>(() => SalesTaxRules.Material("Dòng 1", 100, null, 200));
        Assert.Throws<ErpException>(() => SalesTaxRules.Material("Dòng 1", 1_000, 10, 12.5m));
    }
}
