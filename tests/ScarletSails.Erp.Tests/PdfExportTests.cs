using System.Text.Json;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace ScarletSails.Erp.Tests;

public class PdfExportTests
{
    private static string AllText(byte[] pdf)
    {
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf, 0, 4));
        using var doc = PdfDocument.Open(pdf);
        // page.Text dính các dòng vào nhau → dùng bộ trích theo thứ tự nội dung.
        return string.Join("\n", doc.GetPages().Select(p => ContentOrderTextExtractor.GetText(p)));
    }

    private static List<JsonElement> Row(params object?[] v) => v.Select(x => JsonSerializer.SerializeToElement(x)).ToList();

    [Fact]
    public void Table_pdf_embeds_vietnamese_text_formats_money_and_totals()
    {
        var req = new XlsxRequest("Sổ chi tiết công nợ", "Từ 01/01/2026 đến 31/12/2026",
            [new("Ngày", "date", 90), new("Diễn giải", "text", 260), new("Phát sinh Nợ", "money", 120), new("Có hàng", "bool", 60)],
            [Row("2026-01-09", "Bán hàng cho Công ty Thương mại Ánh Dương", 38500000m, true), Row("2026-02-10", "Thu tiền — đợt 1", 0m, false)],
            Row(null, null, 38500000m, null), "so-cong-no");
        var text = AllText(Pdf.WriteTable(req, "Công ty TNHH Mặc định", new DateTime(2026, 12, 7, 9, 30, 0)));
        Assert.Contains("SỔ CHI TIẾT CÔNG NỢ", text);
        Assert.Contains("Công ty Thương mại Ánh Dương", text);
        Assert.Contains("09/01/2026", text);
        Assert.Contains("38.500.000", text);
        Assert.Contains("Tổng cộng", text);
        Assert.Contains("Công ty TNHH Mặc định", text);
        Assert.Contains("Trang 1/1", text);
        Assert.Contains("In lúc 07/12/2026 09:30", text);   // không phụ thuộc dấu ngày của máy chủ
    }

    [Fact]
    public void Wide_table_switches_to_landscape_and_long_table_paginates_with_repeated_header()
    {
        var cols = Enumerable.Range(1, 14).Select(i => new XlsxColumn($"Cột số {i}", i % 2 == 0 ? "money" : "text", 110)).ToList();
        var rows = Enumerable.Range(1, 400).Select(r => cols.Select((c, i) => JsonSerializer.SerializeToElement(c.Type == "money" ? (object)(r * 1000m) : $"Dòng {r}")).ToList()).ToList();
        var pdf = Pdf.WriteTable(new XlsxRequest("Bảng rộng", null, cols, rows, null, null), null, DateTime.Now);
        using var doc = PdfDocument.Open(pdf);
        var p1 = doc.GetPage(1);
        Assert.True(p1.Width > p1.Height, "bảng rộng phải in khổ ngang");
        Assert.True(doc.NumberOfPages > 3);
        Assert.Contains("Cột số 1", ContentOrderTextExtractor.GetText(doc.GetPage(doc.NumberOfPages)));
    }

    [Fact]
    public void Table_pdf_rejects_oversized_requests()
    {
        var cols = Enumerable.Range(1, 61).Select(i => new XlsxColumn($"C{i}", "text", 50)).ToList();
        Assert.Throws<ErpException>(() => Pdf.WriteTable(new XlsxRequest("x", null, cols, [], null, null), null, DateTime.Now));
        var rows = Enumerable.Range(0, Pdf.MaxRows + 1).Select(_ => Row("a")).ToList();
        Assert.Throws<ErpException>(() => Pdf.WriteTable(new XlsxRequest("x", null, [new("A", "text", 50)], rows, null, null), null, DateTime.Now));
    }

    private static string InvoiceXml(int? no) => EInvoiceRules.ToText(EInvoiceRules.BuildXml(new EInvoiceDoc(
        "1", "C26TAA", no, new DateTime(2026, 3, 15), "VND", 1, "TM/CK",
        new EInvoiceParty("Công ty TNHH Mặc định", "0100109106", "Số 1 Đường Thử, Hà Nội", null, null, null),
        new EInvoiceParty("Công ty CP Nội thất Minh Hoà", "0109876543", "TP Hồ Chí Minh", null, null, "Chị Lan"),
        [
            new(1, "BAN01", "Bàn làm việc gỗ sồi", "Cái", 2, 3_000_000, 6_000_000, 10, 600_000, 10, 540_000),
            new(2, "DV01", "Lắp đặt", "Lần", 1, 500_000, 500_000, 0, 0, 8, 40_000),
        ], "Giao hàng tại kho")));

    [Fact]
    public void Invoice_pdf_shows_xml_content_and_tax_code()
    {
        var text = AllText(EInvoicePdf.Render(InvoiceXml(12), new("accepted", "production", "M1-26-ABCDE-12345", "GL12345", "Giả lập", null)));
        Assert.Contains("HÓA ĐƠN GIÁ TRỊ GIA TĂNG", text);
        Assert.Contains("00000012", text);
        Assert.Contains("Ngày 15 tháng 03 năm 2026", text);
        Assert.Contains("Công ty CP Nội thất Minh Hoà", text);
        Assert.Contains("Bàn làm việc gỗ sồi", text);
        Assert.Contains("5.400.000", text);
        Assert.Contains("6.480.000", text);       // 5.400.000 (đã trừ CK) + 500.000 + thuế 540.000 + 40.000
        Assert.Contains("Sáu triệu bốn trăm tám mươi nghìn đồng chẵn", text);
        Assert.Contains("M1-26-ABCDE-12345", text);
        Assert.Contains("GL12345", text);
        Assert.Contains("Ngày: 15/03/2026", text);
        Assert.DoesNotContain("KHÔNG CÓ GIÁ TRỊ", text);
    }

    [Theory]
    [InlineData("draft", "production", "BẢN NHÁP")]
    [InlineData("accepted", "test", "BẢN THỬ")]
    [InlineData("cancelled", "production", "ĐÃ HUỶ")]
    public void Invoice_pdf_watermarks_non_legal_copies(string status, string env, string mark)
    {
        Assert.StartsWith(mark, EInvoicePdf.WatermarkText(new(status, env, null, null, null, null)));
        var text = AllText(EInvoicePdf.Render(InvoiceXml(status == "draft" ? null : 3), new(status, env, null, null, "Giả lập", status == "cancelled" ? "Sai mã số thuế" : null)));
        Assert.Contains(mark, text);
        if (status == "draft") Assert.Contains("(chưa cấp)", text);
        if (status == "cancelled") Assert.Contains("Sai mã số thuế", text);
    }
}
