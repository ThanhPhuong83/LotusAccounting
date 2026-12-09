using ScarletSails.Erp.Api.Domain;
using Xunit;

namespace ScarletSails.Erp.Tests;

public class BankConfirmTests
{
    [Fact]
    public void Gold_accounts_need_a_gold_currency_and_the_other_way_round()
    {
        Assert.True(GoldRules.IsGoldAccount("1113") && GoldRules.IsGoldAccount("11231") && !GoldRules.IsGoldAccount("1112") && !GoldRules.IsGoldAccount(null));
        Assert.Contains("TK 1123 là vàng tiền tệ", GoldRules.VoucherProblem([("1123", "1121")], "VND", false));
        Assert.Contains("XAU là vàng tiền tệ", GoldRules.VoucherProblem([("6428", "1111")], "XAU", true));
        Assert.Null(GoldRules.VoucherProblem([("1123", "1121")], "XAU", true));
        Assert.Null(GoldRules.VoucherProblem([("1122", "1121")], "USD", false));
        Assert.Contains("số dư đầu kỳ nhập theo loại vàng", GoldRules.OpeningProblem("1123", "VND", false));
        Assert.Contains("chỉ dùng cho TK 1113 / 1123", GoldRules.OpeningProblem("1122", "XAU", true));
        Assert.Null(GoldRules.OpeningProblem("1113", "XAU", true));
    }

    [Fact]
    public void Bank_account_currency_follows_the_gl_account()
    {
        Assert.Contains("loại tiền phải là VND", GoldRules.BankAccountProblem("11211", "USD", false));
        Assert.Contains("chọn một ngoại tệ", GoldRules.BankAccountProblem("1122", "VND", false));
        Assert.Contains("chọn một ngoại tệ", GoldRules.BankAccountProblem("1122", "XAU", true));
        Assert.Contains("chọn một loại vàng", GoldRules.BankAccountProblem("1123", "USD", false));
        Assert.Null(GoldRules.BankAccountProblem("1123", "XAU", true));
        Assert.Null(GoldRules.BankAccountProblem("1122", "USD", false));
        Assert.Null(GoldRules.BankAccountProblem("1121", "VND", false));
    }

    [Fact]
    public void Difference_is_booked_at_the_bank_figure_through_1388_and_3388()
    {
        var date = new DateTime(2026, 12, 31);
        // Sổ 30 chỉ, ngân hàng xác nhận 29,5 chỉ → giấy báo nợ Nợ 1388 / Có 1123 0,5 chỉ.
        var less = BankConfirm.Settle(30, 29.5m, "1123", "XNS2612001", date, "XAU", gold: true)!;
        Assert.Equal(("BN", "1388", "1123", 0.5m), (less.VoucherType, less.Debit, less.Credit, less.Amount));
        Assert.StartsWith("Số dư vàng XAU gửi ngân hàng theo ngân hàng nhỏ hơn sổ", less.Description);
        // Sổ 100.000.000, ngân hàng 100.250.000 → giấy báo có Nợ 1121 / Có 3388 250.000.
        var more = BankConfirm.Settle(100_000_000, 100_250_000, "1121", "XNS2612002", date)!;
        Assert.Equal(("BC", "1121", "3388", 250_000m), (more.VoucherType, more.Debit, more.Credit, more.Amount));
        Assert.Null(BankConfirm.Settle(5, 5, "1123", "x", date, "XAU", true));

        Assert.Contains("không được âm", BankConfirm.AmountProblem(-1, "XAU", 2, "chỉ"));
        Assert.Contains("vàng (chỉ) có tối đa 2 số lẻ", BankConfirm.AmountProblem(1.255m, "XAU", 2, "chỉ"));
        Assert.Contains("VND không có số lẻ", BankConfirm.AmountProblem(1.5m, "VND", 0, null));
        Assert.Null(BankConfirm.AmountProblem(29.5m, "XAU", 2, "chỉ"));
    }

    [Fact]
    public void Confirmation_pdf_renders_for_vnd_and_gold()
    {
        var c = new PrintCompany("Công ty Thử", "Hà Nội", "0100000000", "Nguyễn Giám Đốc", "Trần Kế Toán", "Lê Thủ Quỹ");
        var vnd = new BankConfirmDoc(c, "XNS2612001", new DateTime(2026, 12, 31), "VCB · 0011 · Vietcombank", "1121", "VND", "Việt Nam đồng", 0, null,
            0, 100_000_000, 0, 100_250_000, null, "Thư xác nhận 125/VCB", null, null, null, "Người lập");
        var gold = vnd with { Account = "1123", Currency = "XAU", CurrencyName = "Vàng miếng 99,99", Decimals = 2, GoldUnit = "chỉ", BookFc = 30, Book = 456_000_000,
            ConfirmedFc = 29.5m, Confirmed = 448_400_000, Rate = 15_200_000 };
        foreach (var d in new[] { vnd, gold })
        {
            var pdf = VoucherPrint.BankConfirmSheet(d);
            Assert.True(pdf.Length > 1000 && System.Text.Encoding.ASCII.GetString(pdf, 0, 4) == "%PDF");
        }
    }
}
