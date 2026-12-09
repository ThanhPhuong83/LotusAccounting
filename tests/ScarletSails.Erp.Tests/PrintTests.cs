using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

/// <summary>Bản in PDF chứng từ và báo cáo tài chính theo mẫu.</summary>
public class PrintTests
{
    private static readonly PrintCompany Company = new("Công ty Thử", "Hà Nội", "0100000000", "Nguyễn Giám Đốc", "Trần Kế Toán", "Lê Thủ Quỹ");

    private static bool IsPdf(byte[] b) => b.Length > 1000 && System.Text.Encoding.ASCII.GetString(b, 0, 4) == "%PDF";

    [Theory]
    [InlineData("PT")]
    [InlineData("PC")]
    [InlineData("PK")]
    public void Voucher_pdf_renders(string type)
    {
        var d = new VoucherPrintDoc(Company, type, type + "0001", new DateTime(2026, 5, 3), "KH001", "Công ty B", "TP HCM", "Anh C", "Thu tiền hàng",
            "VND", 1, 1_500_000, 1_500_000, 2, null, "Người lập", [new("Thu tiền hàng", "1111", "131", 1_500_000, 1_500_000, "KH001")]);
        Assert.True(IsPdf(VoucherPrint.Voucher(d)));
    }

    [Theory]
    [InlineData("PC")]
    [InlineData("PK")]
    public void Gold_voucher_pdf_renders_in_vnd(string type)
    {
        var d = new VoucherPrintDoc(Company, type, type + "0002", new DateTime(2026, 12, 9), null, null, null, "Tiệm vàng", "Mua vàng miếng",
            "XAU", 15_200_000, 5, 76_000_000, 0, null, "Người lập", [new("Mua vàng", "1113", "1111", 5, 76_000_000, null)], "chỉ");
        Assert.True(IsPdf(VoucherPrint.Voucher(d)));
    }

    [Fact]
    public void Cash_count_pdf_renders_vnd_foreign_and_gold()
    {
        CashCount.Member[] m = [new("Trần Kế Toán", "Kế toán", "Kế toán")];
        var vnd = new CashCountDoc(Company, "KKQ2612001", new DateTime(2026, 12, 9), "16:00", "1111", 5_000_000, [new(500_000, 9)], m, null, null, null);
        Assert.True(IsPdf(VoucherPrint.CashCountSheet(vnd)));
        var usd = vnd with { Account = "1112", Book = 31_750_000, Denominations = [new(100, 12)], Foreign = new("USD", 2, 1_250, 1_200, 25_400) };
        Assert.True(IsPdf(VoucherPrint.CashCountSheet(usd)));
        var gold = vnd with { Account = "1113", Book = 380_000_000, Denominations = [new(10, 2), new(1, 4)], Foreign = new("XAU", 2, 25, 24, 15_200_000, "chỉ", "Vàng miếng 99,99") };
        Assert.True(IsPdf(VoucherPrint.CashCountSheet(gold)));
    }

    [Theory]
    [InlineData(false, 120_000_000)]
    [InlineData(true, 0)]
    [InlineData(false, -5_000_000)]
    public void Debt_confirmation_pdf_renders(bool payable, double opening)
    {
        var d = new DebtConfirmDoc(Company, "024 1234 5678", "KH001", "Công ty B", "TP HCM", "0312345678", payable ? "331" : "131", payable,
            new DateTime(2026, 1, 1), new DateTime(2026, 3, 31), (decimal)opening,
            [new(new DateTime(2026, 1, 10), "HD26010001", "0000123", "Bán hàng", 50_000_000, 0), new(new DateTime(2026, 2, 15), "PT26020001", null, "Thu tiền", 0, 60_000_000)]);
        Assert.True(IsPdf(VoucherPrint.DebtConfirmation(d)));
        Assert.True(IsPdf(VoucherPrint.DebtConfirmation(d with { Lines = [] })));
    }

    [Fact]
    public void Trade_pdf_renders_sale_and_transfer()
    {
        TradePrintLine[] lines = [new("BAN01", "Bàn làm việc", "Cái", null, 2, 3_000_000, 6_000_000, 0, 10, 600_000, "KHO1", "KHO2")];
        var hd = new TradePrintDoc(Company, "HD", "HD0001", new DateTime(2026, 5, 3), "Công ty B", "0312345678", "TP HCM", null, "Bán hàng",
            "1C26TAA", "00000001", new DateTime(2026, 5, 3), 6_000_000, 0, 600_000, 6_600_000, 4_000_000, "131, 632", "5111, 33311, 1561", "A", lines);
        Assert.True(IsPdf(VoucherPrint.Trade(hd)));
        Assert.True(IsPdf(VoucherPrint.Trade(hd with { Type = "CK" })));
    }

    [Fact]
    public void Financial_statement_prints_pdf_and_excel()
    {
        var d = new FsPrint("Công ty Thử", "Hà Nội", "0100000000", "GĐ", "KTT", "B01", "Báo cáo tình hình tài chính", new DateTime(2026, 1, 1),
            new DateTime(2026, 12, 31), "Số cuối kỳ", "Số đầu năm",
            [new("", "TÀI SẢN", 0, true, null, null, null), new("110", "Tiền", 1, false, "V.01", 1_000_000, -5_000)]);
        Assert.True(IsPdf(FinancialStatementPrint.Pdf(d)));
        var x = FinancialStatementPrint.Excel(d);
        Assert.Equal((byte)'P', x[0]);
    }
}
