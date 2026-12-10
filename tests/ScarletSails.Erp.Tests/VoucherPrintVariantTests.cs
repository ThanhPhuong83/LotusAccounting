using ScarletSails.Erp.Api.Domain;
using UglyToad.PdfPig;
using Xunit;

namespace ScarletSails.Erp.Tests;

public class VoucherPrintVariantTests
{
    private static VoucherPrintDoc Doc(string type = "PT", string currency = "VND", decimal total = 1_250_000) =>
        new(new PrintCompany("Cong ty A", "Ha Noi", "0101234567", "Giam doc", "KTT", "Thu quy"), type, "PT26120001", new DateTime(2026, 12, 10),
            "KH01", "Khach hang", "Ha Noi", "Nguyen Van A", "Thu tien hang", currency, currency == "VND" ? 1 : 25_000, total, currency == "VND" ? total : total * 25_000,
            1, null, "Ke toan", [new VoucherPrintLine("Thu tien hang", "1111", "131", total, currency == "VND" ? total : total * 25_000, "KH01")]);

    private static (int Pages, string Text) Read(byte[] pdf)
    {
        using var d = PdfDocument.Open(pdf);
        // Trích chữ PDF mất dấu cách giữa các từ — so sánh sau khi bỏ khoảng trắng.
        return (d.NumberOfPages, string.Concat(d.GetPages().Select(p => p.Text)).Replace(" ", ""));
    }

    [Theory]
    [InlineData(1_250_000, "VND", "One million two hundred fifty thousand dong.")]
    [InlineData(1234.5, "USD", "One thousand two hundred thirty-four US dollars and fifty cents.")]
    [InlineData(0, "VND", "Zero dong.")]
    public void English_amount_words(decimal v, string cur, string expected) => Assert.Equal(expected, VoucherPrint.EnglishAmount(v, cur));

    [Fact]
    public void Two_copies_print_two_pages_labeled()
    {
        var (pages, text) = Read(VoucherPrint.Voucher(Doc(), copies: 2));
        Assert.Equal(2, pages);
        Assert.Contains("Liên 1".Replace(" ", ""), text);
        Assert.Contains("Liên 2".Replace(" ", ""), text);
        Assert.Equal(1, Read(VoucherPrint.Voucher(Doc())).Pages);
    }

    [Fact]
    public void Bilingual_has_english_labels_and_words()
    {
        var (_, text) = Read(VoucherPrint.Voucher(Doc("PC", "USD", 100), bilingual: true));
        Assert.Contains("PAYMENT VOUCHER".Replace(" ", ""), text);
        Assert.Contains("Payee", text);
        Assert.Contains("One hundred US dollars".Replace(" ", ""), text);
        var (_, journal) = Read(VoucherPrint.Voucher(Doc("PK"), bilingual: true));
        Assert.Contains("JOURNAL VOUCHER".Replace(" ", ""), journal);
    }
}
