using ScarletSails.Erp.Api.Domain;
using Xunit;

namespace ScarletSails.Erp.Tests;

public class CashCountTests
{
    [Fact]
    public void Total_and_difference_follow_form_08a()
    {
        CashCount.Denom[] d = [new(500_000, 10), new(200_000, 3), new(10_000, 7), new(500, 4)];
        Assert.Equal(5_672_000m, CashCount.Total(d));
        Assert.Equal(28_000m, CashCount.Difference(5_700_000, 5_672_000)); // III = I − II: dương = thiếu
    }

    [Fact]
    public void Surplus_is_a_receipt_to_3381_and_shortage_a_payment_from_1381()
    {
        var date = new DateTime(2026, 3, 31);
        var surplus = CashCount.Settle(1_000_000, 1_050_000, "1111", "KKQ2603001", date)!;
        Assert.Equal(("PT", "1111", "3381", 50_000m), (surplus.VoucherType, surplus.Debit, surplus.Credit, surplus.Amount));
        Assert.Contains("thừa", surplus.Description);
        var shortage = CashCount.Settle(1_000_000, 980_000, "1111", "KKQ2603001", date)!;
        Assert.Equal(("PC", "1381", "1111", 20_000m), (shortage.VoucherType, shortage.Debit, shortage.Credit, shortage.Amount));
        Assert.Null(CashCount.Settle(1_000_000, 1_000_000, "1111", "x", date));
    }

    [Fact]
    public void Denominations_are_completed_sorted_and_checked()
    {
        var n = CashCount.Normalize([new(10_000, 5), new(3_000, 1)]);
        Assert.Equal(12, n.Count); // 11 mệnh giá chuẩn + 3.000 tự thêm
        Assert.Equal(500_000m, n[0].Value);
        Assert.Equal(5, n.Single(x => x.Value == 10_000).Count);
        Assert.Contains("lớn hơn 0", CashCount.Problem([new(0, 1)]));
        Assert.Contains("không được âm", CashCount.Problem([new(1000, -1)]));
        Assert.Contains("một dòng", CashCount.Problem([new(1000, 1), new(1000, 2)]));
        Assert.Contains("số nguyên", CashCount.Problem([new(1000.5m, 1)]));
        Assert.Null(CashCount.Problem([new(1000, 0)]));
    }
}
