using System.Text;
using System.Text.Json;
using ClosedXML.Excel;
using ScarletSails.Erp.Api.Infrastructure;
using Xunit;

namespace ScarletSails.Erp.Tests;

/// <summary>Kết xuất bảng lớn: Excel ghi theo luồng (XlsxTableWriter) + đọc thân yêu cầu một JsonDocument (ExportBody).</summary>
public class ExportTableTests
{
    private static XlsxRequest Parse(string json, int maxRows = 1000) =>
        ExportBody.Parse(JsonDocument.Parse(json).RootElement, maxRows, "Tối đa {0:N0} dòng");

    [Fact]
    public void Excel_keeps_the_report_layout()
    {
        var req = Parse("""
            {"title": "Sổ chi tiết tài khoản", "subtitle": "Từ 01/01/2026 đến 31/12/2026",
             "columns": [{"title": "Ngày", "type": "date", "width": 90}, {"title": "Số CT", "type": "text"}, {"title": "Diễn giải"},
                         {"title": "Nợ", "type": "money", "width": 120}, {"title": "Tỷ lệ", "type": "number"}, {"title": "Đã khớp", "type": "bool"}],
             "rows": [["2026-01-05", "PT001", "Thu tiền", 1500000, 0.125, true],
                      ["2026-01-06T00:00:00", "PT002", "  có khoảng trắng  ", "2500000.5", null, false],
                      [null, 12, "", 0]],
             "totals": [null, null, null, 4000000.5, null, null], "file_name": "so-chi-tiet"}
            """);
        Assert.Equal("so-chi-tiet", req.FileName);
        var bytes = Excel.Write(req, "Công ty A");
        using var wb = new XLWorkbook(new MemoryStream(bytes));
        var ws = wb.Worksheets.First();
        Assert.Equal("Sổ chi tiết tài khoản", ws.Name);
        Assert.Equal("Công ty A", ws.Cell(1, 1).GetString());
        Assert.True(ws.Cell(1, 1).Style.Font.Bold);
        Assert.Equal("SỔ CHI TIẾT TÀI KHOẢN", ws.Cell(2, 1).GetString());
        Assert.Equal(14, ws.Cell(2, 1).Style.Font.FontSize);
        Assert.Contains(ws.MergedRanges, r => r.RangeAddress.ToString() == "A2:F2");
        Assert.Contains(ws.MergedRanges, r => r.RangeAddress.ToString() == "A3:F3");
        Assert.True(ws.Cell(3, 1).Style.Font.Italic);

        // Đầu cột ở dòng 5 (dòng 4 trống), tô nền, cố định tới đầu cột, lặp khi in.
        Assert.Equal("Ngày", ws.Cell(5, 1).GetString());
        Assert.True(ws.Cell(5, 4).Style.Font.Bold);
        Assert.Equal(XLColor.FromHtml("#E8EFE4").Color.ToArgb(), ws.Cell(5, 4).Style.Fill.BackgroundColor.Color.ToArgb());
        Assert.Equal(5, ws.SheetView.SplitRow);
        Assert.Equal(5, ws.PageSetup.FirstRowToRepeatAtTop);
        Assert.Equal(5, ws.PageSetup.LastRowToRepeatAtTop);
        Assert.Equal(XLPageOrientation.Portrait, ws.PageSetup.PageOrientation);

        Assert.Equal(new DateTime(2026, 1, 5), ws.Cell(6, 1).GetDateTime());
        Assert.Equal("dd/mm/yyyy", ws.Cell(6, 1).Style.NumberFormat.Format);
        Assert.Equal(new DateTime(2026, 1, 6), ws.Cell(7, 1).GetDateTime());
        Assert.Equal(1_500_000d, ws.Cell(6, 4).GetDouble());
        Assert.Equal("#,##0;(#,##0);\"\"", ws.Cell(6, 4).Style.NumberFormat.Format);
        Assert.Equal(2_500_000.5d, ws.Cell(7, 4).GetDouble());   // chuỗi số ở cột tiền → số
        Assert.Equal(0.125d, ws.Cell(6, 5).GetDouble());
        Assert.Equal("✓", ws.Cell(6, 6).GetString());
        Assert.True(ws.Cell(7, 6).IsEmpty());
        Assert.Equal("  có khoảng trắng  ", ws.Cell(7, 3).GetString());
        Assert.Equal(12d, ws.Cell(8, 2).GetDouble());            // số ở cột chữ giữ là số (như trước)
        Assert.True(ws.Cell(8, 1).IsEmpty());

        Assert.Equal("Tổng cộng", ws.Cell(9, 1).GetString());
        Assert.True(ws.Cell(9, 1).Style.Font.Bold);
        Assert.Equal(4_000_000.5d, ws.Cell(9, 4).GetDouble());
        Assert.Equal(XLBorderStyleValues.Thin, ws.Cell(9, 4).Style.Border.TopBorder);
        Assert.Equal(XLBorderStyleValues.Thin, ws.Cell(9, 1).Style.Border.LeftBorder);
        Assert.Equal(XLBorderStyleValues.Hair, ws.Cell(6, 2).Style.Border.LeftBorder);
        Assert.Equal(XLBorderStyleValues.Thin, ws.Cell(6, 6).Style.Border.RightBorder);
        Assert.Equal(9, ws.LastRowUsed()!.RowNumber());
    }

    [Fact]
    public void Excel_without_company_or_subtitle_and_wide_table_prints_landscape()
    {
        var cols = string.Join(",", Enumerable.Range(1, 30).Select(i => $$"""{"title": "C{{i}}", "type": "money"}"""));
        var req = Parse($$"""{"title": "Bảng rộng", "columns": [{{cols}}], "rows": [[1, 2, 3]]}""");
        using var wb = new XLWorkbook(new MemoryStream(Excel.Write(req, null)));
        var ws = wb.Worksheets.First();
        Assert.Equal("BẢNG RỘNG", ws.Cell(1, 1).GetString());
        Assert.Contains(ws.MergedRanges, r => r.RangeAddress.ToString() == "A1:AD1");
        Assert.Equal("C30", ws.Cell(3, 30).GetString());
        Assert.Equal(3, ws.SheetView.SplitRow);
        Assert.Equal(3d, ws.Cell(4, 3).GetDouble());
        Assert.True(ws.Cell(4, 30).IsEmpty());                    // dòng thiếu ô → ô trống có viền
        Assert.Equal(XLPageOrientation.Landscape, ws.PageSetup.PageOrientation);
        Assert.Equal("AD", XlsxTableWriter.ColumnName(30));
        Assert.Equal("ZZ", XlsxTableWriter.ColumnName(702));
        Assert.Equal("AAA", XlsxTableWriter.ColumnName(703));
    }

    [Fact]
    public void Excel_text_is_cleaned_and_never_a_formula()
    {
        var bad = "A\u0001B\u0008C￾" + "😀";
        var long40k = new string('x', 40_000);
        var req = new XlsxRequest("Thử / [lỗi]:*?", null, [new("Tên", "text", 120), new("Ghi chú", "text", 100)],
            [[J(bad), J("=SUM(A1:A2)")], [J(long40k), J("@cmd")], [J("+1"), J("-2")]], null, null);
        using var wb = new XLWorkbook(new MemoryStream(Excel.Write(req, null)));
        var ws = wb.Worksheets.First();
        Assert.Equal("Thử  lỗi", ws.Name);
        Assert.Equal("ABC😀", ws.Cell(4, 1).GetString());
        Assert.Equal(32_767, ws.Cell(5, 1).GetString().Length);
        foreach (var (r, c) in new[] { (4, 2), (5, 2), (6, 1), (6, 2) })
        {
            Assert.False(ws.Cell(r, c).HasFormula);
            Assert.Equal(XLDataType.Text, ws.Cell(r, c).DataType);
            Assert.True(ws.Cell(r, c).Style.IncludeQuotePrefix);
        }
        Assert.False(ws.Cell(4, 1).Style.IncludeQuotePrefix);
    }

    [Fact]
    public void Excel_streams_large_tables()
    {
        var rows = Enumerable.Range(1, 60_000)
            .Select(i => new List<JsonElement> { J($"2026-{1 + i % 12:00}-01"), J($"HD{i:000000}"), J($"Bán hàng {i}"), J(i * 1000m) }).ToList();
        var req = new XlsxRequest("Lớn", null, [new("Ngày", "date", 90), new("Số", "text", 90), new("Diễn giải", "text", 200), new("Tiền", "money", 120)],
            rows, [J(null), J(null), J(null), J(1_800_030_000_000m)], null);
        var bytes = Excel.Write(req, "Công ty A");
        using var wb = new XLWorkbook(new MemoryStream(bytes));
        var ws = wb.Worksheets.First();
        Assert.Equal("HD060000", ws.Cell(4 + 60_000, 2).GetString());
        Assert.Equal(60_000_000d, ws.Cell(4 + 60_000, 4).GetDouble());
        Assert.Equal(1_800_030_000_000d, ws.Cell(5 + 60_000, 4).GetDouble());
        Assert.Throws<ErpException>(() => Excel.Write(req with { Rows = Enumerable.Repeat(rows[0], Excel.MaxRows + 1).ToList() }, null));
    }

    [Fact]
    public void Export_body_checks_rows_before_reading_them()
    {
        var ex = Assert.Throws<ErpException>(() => Parse("""{"title": "x", "columns": [{"title": "A"}], "rows": [[1], [2], [3]]}""", maxRows: 2));
        Assert.Equal("Tối đa 2 dòng", ex.Message);
        // Tên thuộc tính không phân biệt hoa / thường; fileName kiểu camelCase cũng nhận.
        var req = Parse("""{"Title": "T", "COLUMNS": [{"Title": "A", "Type": "money", "Width": 80}], "Rows": [[1]], "fileName": "f"}""");
        Assert.Equal(("T", "f", "money", 80d), (req.Title, req.FileName, req.Columns[0].Type, req.Columns[0].Width));
        Assert.Null(req.Totals);
        Assert.Empty(Parse("""{"title": "T", "columns": [{"title": "A"}]}""").Rows);
        Assert.Throws<ErpException>(() => Parse("[1, 2]"));
        Assert.Throws<ErpException>(() => Parse("""{"title": "T", "columns": [1], "rows": []}"""));
        Assert.Throws<ErpException>(() => Parse("""{"title": "T", "columns": [{"title": "A"}], "rows": [1]}"""));
    }

    [Fact]
    public async Task Export_body_reads_one_document_and_reports_bad_json()
    {
        var json = """{"title": "Sổ", "columns": [{"title": "A", "type": "money"}], "rows": [[1], [2.5]], "totals": [3.5]}""";
        using (var body = await ExportBody.ReadAsync(new MemoryStream(Encoding.UTF8.GetBytes(json)), 10, "{0}", default))
        {
            Assert.Equal(2, body.Request.Rows.Count);
            Assert.Equal(2.5m, body.Request.Rows[1][0].GetDecimal());
            Assert.Equal(3.5m, body.Request.Totals![0].GetDecimal());
            Assert.StartsWith("PK", Encoding.ASCII.GetString(Excel.Write(body.Request, null), 0, 2));
        }
        var bad = await Assert.ThrowsAsync<ErpException>(() => ExportBody.ReadAsync(new MemoryStream("{\"title\": "u8.ToArray()), 10, "{0}", default));
        Assert.Equal("Dữ liệu kết xuất không hợp lệ.", bad.Message);
    }

    private static JsonElement J(object? v) => JsonSerializer.SerializeToElement(v);
}
