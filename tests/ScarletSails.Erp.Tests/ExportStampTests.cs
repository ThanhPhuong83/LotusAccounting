using System.IO.Compression;
using System.Text.Json;
using ClosedXML.Excel;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Tests;

/// <summary>Đếm dòng / đóng dấu người xuất lên tệp dựng sẵn của các điểm xuất riêng (237).</summary>
public class ExportStampTests
{
    private const string Stamp = "Xuất bởi kt&1 (Nguyễn Văn A) lúc 15/12/2026 14:05";
    // Chuỗi mã chân trang thư viện Excel trả về (ký tự & thật viết &&).
    private static readonly string Coded = Stamp.Replace("&", "&&");

    private static string Sheet(byte[] bytes, string name = "xl/worksheets/sheet1.xml")
    {
        using var zip = new ZipArchive(new MemoryStream(bytes));
        using var r = new StreamReader(zip.GetEntry(name)!.Open());
        return r.ReadToEnd();
    }

    [Fact]
    public void Footer_sections_are_merged()
    {
        Assert.Equal("&LXuất bởi a&&b", ExportStamp.SetLeft("", "Xuất bởi a&b"));
        Assert.Equal("&LXuất bởi a&CTrang &P&R&D", ExportStamp.SetLeft("&CTrang &P&R&D", "Xuất bởi a"));
        Assert.Equal("&LCty A\nXuất bởi a&RTrang &P", ExportStamp.SetLeft("&LCty A&RTrang &P", "Xuất bởi a"));
        // Chữ không mã phần nằm giữa; "&&L" là ký tự & và chữ L thật, không phải mã phần trái.
        Assert.Equal("&LXuất bởi a&CA &&L B", ExportStamp.SetLeft("A &&L B", "Xuất bởi a"));
        Assert.Equal("&L&\"Arial,Bold\"X\nXuất bởi a", ExportStamp.SetLeft("&L&\"Arial,Bold\"X", "Xuất bởi a"));
    }

    [Fact]
    public void Xlsx_rows_counted_across_sheets()
    {
        using var wb = new XLWorkbook();
        var a = wb.AddWorksheet("A");
        for (var i = 1; i <= 5; i++) a.Cell(i, 1).Value = i;
        var b = wb.AddWorksheet("B");
        b.Cell(1, 1).Value = "x"; b.Cell(3, 2).Value = "y";
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        Assert.Equal(7, ExportStamp.XlsxRows(ms.ToArray()));
    }

    [Fact]
    public void Xlsx_stamp_inserted_before_table_parts_and_merged_into_existing_footer()
    {
        using var wb = new XLWorkbook();
        var a = wb.AddWorksheet("Bang");
        a.Cell(1, 1).Value = "Mã"; a.Cell(1, 2).Value = "Tên";
        a.Cell(2, 1).Value = "KH01"; a.Cell(2, 2).Value = "Cty A";
        a.Range("A1:B2").CreateTable("T1"); // tableParts phải đứng sau headerFooter
        var b = wb.AddWorksheet("Co chan trang");
        b.Cell(1, 1).Value = 1;
        b.PageSetup.Footer.Center.AddText("Trang &P", XLHFOccurrence.AllPages);
        using var ms = new MemoryStream();
        wb.SaveAs(ms);

        var stamped = ExportStamp.XlsxStamp(ms.ToArray(), Stamp);
        var s1 = Sheet(stamped);
        Assert.True(s1.IndexOf("headerFooter>", StringComparison.Ordinal) < s1.IndexOf("tableParts ", StringComparison.Ordinal));
        Assert.Contains("&amp;LXuất bởi kt&amp;&amp;1", s1);

        // Mở lại bằng thư viện Excel: tệp hợp lệ, dữ liệu giữ nguyên, chân trang có dấu (phần giữa cũ còn nguyên).
        using var back = new XLWorkbook(new MemoryStream(stamped));
        Assert.Equal("Cty A", back.Worksheet("Bang").Cell(2, 2).GetString());
        Assert.Equal(Coded, back.Worksheet("Bang").PageSetup.Footer.Left.GetText(XLHFOccurrence.OddPages));
        var f = back.Worksheet("Co chan trang").PageSetup.Footer;
        Assert.Equal(Coded, f.Left.GetText(XLHFOccurrence.OddPages));
        Assert.Contains("Trang", f.Center.GetText(XLHFOccurrence.OddPages));
        Assert.Equal(3, ExportStamp.XlsxRows(stamped));
    }

    [Fact]
    public void Xlsx_stamp_on_table_writer_output_keeps_page_number()
    {
        var req = new XlsxRequest("Danh sách", null, [new XlsxColumn("Mã", "text", null)], [[JsonDocument.Parse("\"KH01\"").RootElement]], null, null);
        var s = Sheet(ExportStamp.XlsxStamp(Excel.Write(req, "Cty A"), "Xuất bởi a"));
        Assert.Contains("<oddFooter>&amp;LXuất bởi a&amp;RTrang &amp;P/&amp;N</oddFooter>", s);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(s, "<headerFooter"));
    }

    [Fact]
    public void Pdf_stamp_on_every_page()
    {
        var req = new XlsxRequest("Danh sách", null, [new XlsxColumn("Mã", "text", null)],
            Enumerable.Range(1, 120).Select(i => new List<JsonElement> { JsonDocument.Parse($"\"KH{i:000}\"").RootElement }).ToList(), null, null);
        var pdf = Pdf.WriteTable(req, "Cty A", new DateTime(2026, 12, 15));
        var stamped = ExportStamp.PdfStamp(pdf, "Xuất bởi ketoan1 lúc 15/12/2026 14:05");
        var text = PdfText.Read(stamped) ?? "";
        Assert.Contains("KH001", text);
        var pages = text.Split("Xuất bởi ketoan1").Length - 1;
        Assert.True(pages >= 2, $"dấu trên {pages} trang");
    }

    [Fact]
    public void Files_quota_validation_and_message()
    {
        var s = new ScrapeSettings { BotAgents = ["GPTBot"], ExportFilesPerDay = 5 };
        Assert.Contains(ScrapeRules.Validate(s, out _), e => e.Contains("tối thiểu 10"));
        s.ExportFilesPerDay = 200_000;
        Assert.Contains(ScrapeRules.Validate(s, out _), e => e.Contains("Số tệp xuất"));
        s.ExportFilesPerDay = 50;
        Assert.Empty(ScrapeRules.Validate(s, out _));
        Assert.Equal("Hôm nay bạn đã xuất 50 tệp — đã hết hạn mức 50 tệp / ngày. Liên hệ quản trị nếu cần xuất thêm.", ScrapeRules.ExportFilesMessage(50, 50));
    }
}
