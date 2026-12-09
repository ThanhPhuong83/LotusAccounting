using ScarletSails.Erp.Api.Domain;
using Xunit;

namespace ScarletSails.Erp.Tests;

public class FxBookTests
{
    [Fact]
    public void Accounts_valued_at_book_rate()
    {
        Assert.True(FxBookRules.BookOnCredit("1122"));
        Assert.True(FxBookRules.BookOnCredit("1123"));
        Assert.True(FxBookRules.BookOnCredit("131"));
        Assert.False(FxBookRules.BookOnCredit("1121"));          // tiền VNĐ
        Assert.False(FxBookRules.BookOnCredit("331"));
        Assert.True(FxBookRules.BookOnDebit("331"));
        Assert.True(FxBookRules.BookOnDebit("3411"));
        Assert.False(FxBookRules.BookOnDebit("131"));
        Assert.Equal(25_000m, FxBookRules.Rate(2_500_000, 100));
        Assert.Null(FxBookRules.Rate(-5, 100));
        Assert.Null(FxBookRules.Rate(100, 0));
    }

    [Fact]
    public void Paying_supplier_from_foreign_cash()
    {
        // Nợ 331 theo tỷ giá nợ 25.000 (2,5 tr) / Có 1122 theo bình quân 24.800 (2,48 tr): lãi 20.000 → Nợ 1122 / Có 515.
        var (main, adj) = FxBookRules.Split("331", "1122", 2_540_000, 2_500_000, 2_480_000);
        Assert.Equal(2_500_000, main);
        Assert.Equal(new FxBookRules.Adjust("1122", "515", 20_000), adj);
        // Nợ 331 sổ 24.500, tiền sổ 24.800 → lỗ 30.000: Nợ 635 / Có 1122.
        Assert.Equal((2_450_000m, new FxBookRules.Adjust("635", "1122", 30_000)), FxBookRules.Split("331", "1122", 2_540_000, 2_450_000, 2_480_000));
    }

    [Fact]
    public void Collecting_receivable_expense_transfer_and_untouched_lines()
    {
        // Thu khách: Nợ 1122 theo tỷ giá giao dịch 2,54 tr; Có 131 theo sổ 2,5 tr → lãi 40.000.
        Assert.Equal((2_540_000m, new FxBookRules.Adjust("131", "515", 40_000)), FxBookRules.Split("1122", "131", 2_540_000, null, 2_500_000));
        // Chi phí trả bằng ngoại tệ: chi phí theo giao dịch, tiền theo sổ.
        Assert.Equal((2_540_000m, new FxBookRules.Adjust("1122", "515", 60_000)), FxBookRules.Split("6427", "1122", 2_540_000, null, 2_480_000));
        // Chuyển giữa hai tài khoản ngoại tệ: không chênh lệch, bên Nợ nhận giá trị sổ.
        Assert.Equal((2_480_000m, (FxBookRules.Adjust?)null), FxBookRules.Split("1122", "1122", 2_540_000, null, 2_480_000));
        // Trả nợ USD bằng tiền VNĐ: Có 1121 theo giao dịch, Nợ 331 theo sổ → lỗ.
        Assert.Equal((2_500_000m, new FxBookRules.Adjust("635", "1121", 40_000)), FxBookRules.Split("331", "1121", 2_540_000, 2_500_000, null));
        Assert.Equal((2_540_000m, (FxBookRules.Adjust?)null), FxBookRules.Split("6427", "1121", 2_540_000, null, null));
    }

    [Fact]
    public void Trade_postings_paid_or_settled_at_book_rate()
    {
        // Mua hàng trả ngay bằng 1122: hàng nhập kho theo tỷ giá giao dịch 25.400 (2,54 tr), tiền theo bình quân 25.200 → lãi 20.000.
        Assert.Equal((2_540_000m, new FxBookRules.Adjust("1122", "515", 20_000)), FxBookRules.Split("1561", "1122", 2_540_000, null, 2_520_000));
        Assert.Equal((254_000m, new FxBookRules.Adjust("1122", "515", 2_000)), FxBookRules.Split("1331", "1122", 254_000, null, 252_000));
        // Trả lại hàng mua trừ nợ: Nợ 331 theo tỷ giá nợ 25.000, Có 1561 theo giá trị chứng từ 25.400 → hàng giảm đủ, nợ giảm ít hơn: lỗ 40.000.
        Assert.Equal((2_500_000m, new FxBookRules.Adjust("635", "1561", 40_000)), FxBookRules.Split("331", "1561", 2_540_000, 2_500_000, null));
        // Hàng bán bị trả lại trừ nợ khách: 5213 theo giao dịch, Có 131 theo tỷ giá ghi sổ của khách.
        Assert.Equal((2_540_000m, new FxBookRules.Adjust("131", "515", 40_000)), FxBookRules.Split("5213", "131", 2_540_000, null, 2_500_000));
        // Bán thu ngay / mua chịu: không vế nào theo tỷ giá ghi sổ.
        Assert.False(FxBookRules.Touches("1122", "5111"));
        Assert.False(FxBookRules.Touches("1561", "331"));
        Assert.True(FxBookRules.Touches("1561", "1122"));
        Assert.True(FxBookRules.Touches("331", "1561"));
        Assert.True(FxBookRules.Touches("5213", "131"));
    }

    [Fact]
    public void Recalc_base_value_and_adjust_comparison()
    {
        // Đã lưu VND gốc → dùng luôn.
        Assert.Equal(2_540_000m, FxBookRules.BaseVnd(2_500_000, 2_540_000, true, 100, 25_400));
        // Lưu trước khi có cột: chưa có dòng chênh lệch → amount_vnd chưa quy đổi; có → nguyên tệ × tỷ giá.
        Assert.Equal(2_500_000m, FxBookRules.BaseVnd(2_500_000, null, false, 100, 25_400));
        Assert.Equal(2_540_000m, FxBookRules.BaseVnd(2_500_000, null, true, 100, 25_400));
        Assert.Equal(1_270m, FxBookRules.BaseVnd(0, null, true, 0.05m, 25_400));

        var a = new List<FxBookRules.AdjustLine> { new("635", "1122", 200_000, 7), new("1122", "515", 25_714, null) };
        var b = new List<FxBookRules.AdjustLine> { new("1122", "515", 25_714, null), new("635", "1122", 200_000, 7) };
        Assert.True(FxBookRules.SameAdjusts(a, b));
        Assert.False(FxBookRules.SameAdjusts(a, [new("635", "1122", 160_000, 7), new("1122", "515", 25_714, null)]));
        Assert.False(FxBookRules.SameAdjusts(a, []));
        Assert.Equal(174_286m, FxBookRules.Net(a));     // lỗ 200.000 − lãi 25.714
        Assert.Equal(0m, FxBookRules.Net([]));
    }

    [Fact]
    public void Dirty_mark_after_recalc_depends_on_range()
    {
        var from = new DateTime(2026, 3, 1);
        Assert.Null(FxBookRules.DirtyAfterRecalc(null, from, null));
        // Tính lại đến hết từ ngày ≤ ngày đánh dấu: xong.
        Assert.Null(FxBookRules.DirtyAfterRecalc(new DateTime(2026, 3, 1), from, null));
        Assert.Null(FxBookRules.DirtyAfterRecalc(new DateTime(2026, 4, 20), from, null));
        // Tính từ ngày sau chỗ thay đổi: các chứng từ từ ngày thay đổi đến trước ngày tính vẫn sai.
        Assert.Equal(new DateTime(2026, 2, 27), FxBookRules.DirtyAfterRecalc(new DateTime(2026, 2, 27), from, null));
        // Tính một khoảng: chứng từ sau khoảng vẫn tính trên số dư cũ.
        Assert.Equal(new DateTime(2026, 4, 1), FxBookRules.DirtyAfterRecalc(new DateTime(2026, 3, 5), from, new DateTime(2026, 3, 31)));
        Assert.Equal(new DateTime(2026, 5, 2), FxBookRules.DirtyAfterRecalc(new DateTime(2026, 5, 2), from, new DateTime(2026, 3, 31)));
    }
}
