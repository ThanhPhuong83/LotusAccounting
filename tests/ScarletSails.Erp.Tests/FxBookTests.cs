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
}
