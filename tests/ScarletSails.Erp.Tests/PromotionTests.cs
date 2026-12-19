using ScarletSails.Erp.Api.Domain;
using Xunit;
using static ScarletSails.Erp.Api.Domain.PromotionRules;

namespace ScarletSails.Erp.Tests;

public class PromotionTests
{
    private static Promo Pct(int id, decimal rate, int? item = null, int? group = null, decimal minQty = 0, decimal minAmount = 0)
        => new(id, $"P{id}", $"Giam {rate}%", "percent", item, group, minQty, minAmount, rate, null, null, null, null);
    private static Promo Amt(int id, decimal amount, decimal minAmount = 0) => new(id, $"A{id}", "Giam tien", "amount", null, null, 0, minAmount, null, amount, null, null, null);
    private static Promo GiftP(int id, int item, decimal qty, decimal? per, int? buyItem = null, decimal minQty = 0)
        => new(id, $"G{id}", "Tang hang", "gift", buyItem, null, minQty, 0, null, null, item, qty, per);

    private static readonly Line[] Lines = [new(0, 1, 10, 10, 100_000), new(1, 2, 20, 5, 200_000), new(2, 3, 10, 1, 0)];   // dòng 2 giá 0: không xét

    [Fact]
    public void Percent_applies_to_lines_in_scope_when_minimum_met()
    {
        var r = Apply([Pct(1, 10, group: 10, minQty: 10)], Lines);
        Assert.Equal([new LineDiscount(0, 1, 10, null)], r.Discounts);
        Assert.Equal(100_000, Assert.Single(r.Applied).Value);
        Assert.Empty(Apply([Pct(1, 10, group: 10, minQty: 11)], Lines).Discounts);   // chưa đủ 11
    }

    [Fact]
    public void Better_discount_wins_and_lines_are_not_stacked()
    {
        // 5% mọi hàng = 100.000; 10% nhóm 10 = 100.000 trên dòng 0; giảm 150.000 cho hoá đơn ≥ 1.500.000 → lợi nhất, lấy hết các dòng.
        var r = Apply([Pct(1, 5), Pct(2, 10, group: 10), Amt(3, 150_000, minAmount: 1_500_000)], Lines);
        Assert.Equal([3], r.Applied.Select(a => a.PromotionId));
        Assert.Equal(150_000, r.Discounts.Sum(d => d.Amount));
        Assert.Equal(75_000, r.Discounts.Single(d => d.Index == 0).Amount);   // chia theo tiền hàng 1.000.000 / 2.000.000
        // Không có chương trình giảm tiền: 10% nhóm 10 (dòng 0, 100.000) và 5% còn lại cho dòng 1 (50.000).
        var r2 = Apply([Pct(1, 5), Pct(2, 10, group: 10)], Lines);
        Assert.Equal([new LineDiscount(0, 2, 10, null), new LineDiscount(1, 1, 5, null)], r2.Discounts.OrderBy(d => d.Index));
    }

    [Fact]
    public void Gift_per_quantity_stacks_with_discount()
    {
        var r = Apply([Pct(1, 5), GiftP(9, 3, 1, per: 4, buyItem: 1)], Lines);   // mua 10 hộp mặt hàng 1, mỗi 4 tặng 1 → 2
        Assert.Equal(new Gift(9, 3, 2), Assert.Single(r.Gifts));
        Assert.Equal(2, r.Discounts.Count);
        Assert.Equal(new Gift(9, 3, 1), Assert.Single(Apply([GiftP(9, 3, 1, per: null, minQty: 5)], Lines).Gifts));   // tặng một lần
        Assert.Empty(Apply([GiftP(9, 3, 1, per: 20, buyItem: 1)], Lines).Gifts);
    }

    [Theory]
    [InlineData("percent", 0.0, null, null, null, null, "Chiết khấu")]
    [InlineData("amount", null, 100.5, null, null, null, "số lẻ")]
    [InlineData("gift", null, null, null, 1.0, null, "hàng tặng")]
    [InlineData("other", null, null, null, null, null, "Loại ưu đãi")]
    public void Invalid_setups(string kind, double? rate, double? amount, int? gift, double? giftQty, double? per, string msg)
        => Assert.Contains(msg, Problem(kind, (decimal?)rate, (decimal?)amount, gift, (decimal?)giftQty, (decimal?)per, null, null));

    [Fact]
    public void Item_and_group_scope_are_exclusive() => Assert.NotNull(Problem("percent", 5, null, null, null, null, 1, 2));

    [Fact]
    public void Budget_left_stops_promotion_and_frees_lines_for_others()
    {
        // 10% nhóm 10 (100.000) chỉ còn 99.999 ngân sách → không áp; 5% mọi hàng lấy cả hai dòng.
        var r = Apply([Pct(1, 5), Pct(2, 10, group: 10) with { BudgetLeft = 99_999 }], Lines);
        Assert.Equal([1], r.Applied.Select(a => a.PromotionId));
        Assert.Equal(2, r.Discounts.Count);
        Assert.Equal([2], r.Stopped.Select(a => a.PromotionId));
        Assert.Equal(100_000, r.Stopped[0].Value);
        // Đủ ngân sách: áp bình thường.
        Assert.Contains(2, Apply([Pct(2, 10, group: 10) with { BudgetLeft = 100_000 }], Lines).Applied.Select(a => a.PromotionId));
        // Hàng tặng: mua 15 (mỗi 5 tặng 1) = tặng 3, chỉ còn 1 → không tặng.
        var g = Apply([GiftP(5, 9, 1, 5) with { GiftLeft = 1 }], Lines);
        Assert.Empty(g.Gifts);
        Assert.Equal(3, Assert.Single(g.Stopped).GiftQty);
    }

    [Theory]
    [InlineData(1000, 900, 1150, 0, 150)]     // lần lưu làm vượt
    [InlineData(1000, 900, 1000, 0, null)]    // vừa đủ
    [InlineData(1000, 1200, 1200, 0, null)]   // đã vượt từ trước, không dùng thêm
    [InlineData(1000, 1200, 1100, 0, null)]   // giảm bớt
    [InlineData(1000, 1200, 1201, 0, 201)]    // đã vượt, dùng thêm
    [InlineData(1000, 900, 1002, 2, null)]    // chênh làm tròn từng dòng
    [InlineData(null, 0, 5000, 0, null)]      // không có ngân sách
    public void Over_budget_only_when_this_save_adds_usage(int? budget, int before, int after, int tolerance, int? expected)
        => Assert.Equal((decimal?)expected, OverBudget(budget, before, after, tolerance));

    [Fact]
    public void Budget_tolerance_follows_line_count_and_currency()
    {
        Assert.Equal(3, BudgetTolerance(3, 1));
        Assert.Equal(500, BudgetTolerance(2, 25_000));
    }

    [Fact]
    public void Items_not_allowed_for_promotion_are_ignored()
    {
        Line[] lines = [new(0, 1, 10, 10, 100_000, NoPromotion: true), new(1, 2, 20, 5, 200_000)];
        var r = Apply([Pct(1, 5)], lines);
        Assert.Equal([1], r.Discounts.Select(d => d.Index));
        // Không tính vào điều kiện tối thiểu: mua 10 hàng cấm + 5 hàng khác chưa đủ 6.
        Assert.Empty(Apply([Pct(1, 5, minQty: 6)], lines).Applied);
    }
}
