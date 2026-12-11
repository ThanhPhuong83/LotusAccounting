using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

public class NoInvoicePurchaseTests
{
    [Fact]
    public void Sheet_01_tndn_renders_pdf_with_and_without_lines()
    {
        var company = new PrintCompany("Công ty A", "Hà Nội", "0101234567", "Giám đốc A", null, null);
        var lines = new List<NoInvoiceLine>
        {
            new(1, "MH", "MH001", new DateTime(2026, 2, 3), "Bà Nguyễn Thị A", "Đông Anh", "001190000001", "Rau sạch", 100m, 20_000m, 2_000_000m, null),
            new(2, "MH", "MH002", new DateTime(2026, 2, 15), "Ông C", null, null, "Cá tươi", 5.5m, 30_000m, 165_000m, "Thu mua"),
        };
        foreach (var l in new[] { lines, [] })
        {
            var pdf = VoucherPrint.NoInvoicePurchaseSheet(new NoInvoiceDoc(company, new DateTime(2026, 1, 1), new DateTime(2026, 3, 31), null, "Người mua", l));
            Assert.True(pdf.Length > 1000 && System.Text.Encoding.ASCII.GetString(pdf, 0, 4) == "%PDF");
        }
    }
}
