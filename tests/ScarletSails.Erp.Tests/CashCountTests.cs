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

    [Fact]
    public void Foreign_count_converts_difference_at_count_rate_like_a_voucher_line()
    {
        // Sổ 1.250 USD / 31.750.000 đ → tỷ giá ghi sổ 25.400; đếm được 1.200 USD → thiếu 50 USD = 1.270.000 đ.
        var rate = CashCount.BookRate(1_250m, 31_750_000m);
        Assert.Equal(25_400m, rate);
        var x = CashCount.ForeignResult(1_250m, 31_750_000m, 1_200m, rate!.Value);
        Assert.Equal((50m, 1_270_000m, 30_480_000m), (x.DiffFc, x.DiffVnd, x.CountedVnd));

        // Làm tròn đồng như dòng chứng từ: 0,01 USD × 25.412,34 = 254,12 → 254 đ; III = I − II đúng tới đồng.
        var r2 = CashCount.BookRate(100m, 2_541_234m)!.Value;
        Assert.Equal(25_412.34m, r2);
        var y = CashCount.ForeignResult(100m, 2_541_234m, 99.99m, r2);
        Assert.Equal((0.01m, 254m, 2_540_980m), (y.DiffFc, y.DiffVnd, y.CountedVnd));

        // Thừa: chênh lệch âm, làm tròn theo trị tuyệt đối (giống phiếu thu).
        var z = CashCount.ForeignResult(10m, 254_000m, 10.05m, 25_410m);
        Assert.Equal((-0.05m, -1_271m, 255_271m), (z.DiffFc, z.DiffVnd, z.CountedVnd));

        Assert.Null(CashCount.BookRate(0, 0));
        Assert.Null(CashCount.BookRate(0, 15));
    }

    [Fact]
    public void Foreign_settlement_is_in_original_currency()
    {
        var date = new DateTime(2026, 12, 31);
        var shortage = CashCount.Settle(1_250m, 1_200m, "1112", "KKQ2612002", date, "USD")!;
        Assert.Equal(("PC", "1381", "1112", 50m), (shortage.VoucherType, shortage.Debit, shortage.Credit, shortage.Amount));
        Assert.StartsWith("Ngoại tệ USD thiếu", shortage.Description);
        var surplus = CashCount.Settle(100m, 120m, "1112", "KKQ2612003", date, "EUR")!;
        Assert.Equal(("PT", "1112", "3381", 20m), (surplus.VoucherType, surplus.Debit, surplus.Credit, surplus.Amount));
        Assert.StartsWith("Ngoại tệ EUR thừa", surplus.Description);
    }

    [Fact]
    public void Foreign_denominations_follow_the_currency()
    {
        var usd = CashCount.Normalize([new(20, 3), new(0.25m, 4)], "USD");
        Assert.Equal([100m, 50m, 20m, 10m, 5m, 2m, 1m, 0.25m], usd.Select(d => d.Value));
        Assert.Equal(61m, CashCount.Total(usd));
        Assert.Equal(4, CashCount.Normalize(null, "JPY").Count);
        Assert.Empty(CashCount.Standard("XAF"));
        Assert.Single(CashCount.Normalize([new(500, 2)], "XAF"));
        Assert.Null(CashCount.Problem([new(0.25m, 1)], "USD", 2));
        Assert.Contains("tối đa 2 số lẻ", CashCount.Problem([new(0.255m, 1)], "USD", 2));
        Assert.Contains("JPY là số nguyên", CashCount.Problem([new(0.5m, 1)], "JPY", 0));
    }

    [Fact]
    public void Gold_pieces_follow_the_unit_and_settle_as_gold()
    {
        Assert.Equal([10m, 5m, 2m, 1m, 0.5m], CashCount.Standard("XAU", "chỉ"));
        Assert.Equal([1m, 0.5m, 0.2m, 0.1m], CashCount.Standard("XAU", "Lượng"));
        Assert.Empty(CashCount.Standard("XAU", "gram"));
        var n = CashCount.Normalize([new(10, 2), new(1, 4), new(0.25m, 1)], "XAU", "chỉ");
        Assert.Equal([10m, 5m, 2m, 1m, 0.5m, 0.25m], n.Select(x => x.Value));
        Assert.Equal(24.25m, CashCount.Total(n));
        Assert.Contains("Khối lượng mỗi cái có tối đa 2 số lẻ (chỉ)", CashCount.Problem([new(0.125m, 1)], "XAU", 2, "chỉ"));
        Assert.Contains("Số cái không được âm", CashCount.Problem([new(1, -1)], "XAU", 2, "chỉ"));
        Assert.Null(CashCount.Problem([new(0.5m, 3)], "XAU", 2, "chỉ"));

        // Sổ 25 chỉ / 380.000.000 đ (15.200.000 đ/chỉ), đếm 24 chỉ → thiếu 1 chỉ = 15.200.000.
        var x = CashCount.ForeignResult(25, 380_000_000, 24, CashCount.BookRate(25, 380_000_000)!.Value);
        Assert.Equal((1m, 15_200_000m, 364_800_000m), (x.DiffFc, x.DiffVnd, x.CountedVnd));
        var s = CashCount.Settle(25, 24, "1113", "KKQ2612004", new DateTime(2026, 12, 9), "XAU", gold: true)!;
        Assert.Equal(("PC", "1381", "1113", 1m), (s.VoucherType, s.Debit, s.Credit, s.Amount));
        Assert.StartsWith("Vàng tiền tệ XAU thiếu khi kiểm kê quỹ KKQ2612004", s.Description);
    }
}
