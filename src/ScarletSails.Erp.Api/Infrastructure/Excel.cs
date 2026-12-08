using System.Globalization;
using System.Text.Json;
using ClosedXML.Excel;

namespace ScarletSails.Erp.Api.Infrastructure;

public sealed record XlsxColumn(string Title, string? Type, double? Width);

/// <summary>Yêu cầu kết xuất: lưới trên web gửi cột + dòng đang hiển thị (đã lọc, sắp xếp).</summary>
public sealed record XlsxRequest(string Title, string? Subtitle, List<XlsxColumn> Columns, List<List<JsonElement>> Rows, List<JsonElement>? Totals, string? FileName);

public static class Excel
{
    public const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    public const int MaxRows = 200_000;

    /// <summary>Bảng Excel có tiêu đề, đầu cột, định dạng số tiền #,##0, dòng tổng; cố định dòng đầu cột.</summary>
    public static byte[] Write(XlsxRequest req, string? companyName)
    {
        if (req.Columns is null || req.Columns.Count == 0) throw new ErpException("Không có cột để kết xuất.");
        if (req.Columns.Count > 200) throw new ErpException("Tối đa 200 cột.");
        if ((req.Rows?.Count ?? 0) > MaxRows) throw new ErpException($"Tối đa {MaxRows:N0} dòng mỗi lần kết xuất — hãy lọc bớt.");

        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add(SheetName(req.Title));
        var row = 1;
        if (!string.IsNullOrWhiteSpace(companyName))
            ws.Cell(row++, 1).SetValue(companyName).Style.Font.SetBold();
        var title = ws.Cell(row, 1);
        title.SetValue(req.Title.ToUpperInvariant());
        title.Style.Font.SetBold().Font.SetFontSize(14);
        ws.Range(row, 1, row, req.Columns.Count).Merge().Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
        row++;
        if (!string.IsNullOrWhiteSpace(req.Subtitle))
        {
            ws.Cell(row, 1).SetValue(req.Subtitle).Style.Font.SetItalic();
            ws.Range(row, 1, row, req.Columns.Count).Merge().Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
            row++;
        }
        row++;

        var header = row;
        for (var c = 0; c < req.Columns.Count; c++)
        {
            var cell = ws.Cell(header, c + 1);
            cell.SetValue(req.Columns[c].Title);
            cell.Style.Font.SetBold().Fill.SetBackgroundColor(XLColor.FromHtml("#E8EFE4"))
                .Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center).Alignment.SetWrapText(true);
        }
        row++;
        var first = row;
        foreach (var r in req.Rows ?? [])
        {
            for (var c = 0; c < req.Columns.Count && c < r.Count; c++) SetCell(ws.Cell(row, c + 1), req.Columns[c].Type, r[c]);
            row++;
        }
        if (req.Totals is { Count: > 0 } totals)
        {
            for (var c = 0; c < req.Columns.Count && c < totals.Count; c++) SetCell(ws.Cell(row, c + 1), req.Columns[c].Type, totals[c]);
            if (totals[0].ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) ws.Cell(row, 1).SetValue("Tổng cộng");
            ws.Range(row, 1, row, req.Columns.Count).Style.Font.SetBold().Border.SetTopBorder(XLBorderStyleValues.Thin);
            row++;
        }
        var last = row - 1;
        if (last >= header)
        {
            var range = ws.Range(header, 1, last, req.Columns.Count);
            range.Style.Border.SetOutsideBorder(XLBorderStyleValues.Thin).Border.SetInsideBorder(XLBorderStyleValues.Hair);
        }
        for (var c = 0; c < req.Columns.Count; c++)
        {
            var col = req.Columns[c];
            var fmt = col.Type switch { "money" => "#,##0;(#,##0);\"\"", "number" => "#,##0.###", "date" => "dd/mm/yyyy", _ => null };
            if (fmt != null && last >= first) ws.Range(first, c + 1, last, c + 1).Style.NumberFormat.Format = fmt;
            ws.Column(c + 1).Width = Math.Clamp((col.Width ?? 100) / 7.0, 6, 70);
        }
        ws.SheetView.FreezeRows(header);
        ws.PageSetup.SetPageOrientation(req.Columns.Count > 7 ? XLPageOrientation.Landscape : XLPageOrientation.Portrait);
        ws.PageSetup.FitToPages(1, 0);

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    private static void SetCell(IXLCell cell, string? type, JsonElement v)
    {
        switch (v.ValueKind)
        {
            case JsonValueKind.Number:
                cell.SetValue(v.GetDecimal());
                break;
            case JsonValueKind.True or JsonValueKind.False:
                cell.SetValue(v.GetBoolean() ? "✓" : "");
                break;
            case JsonValueKind.String:
                var s = v.GetString() ?? "";
                if (type == "date" && DateTime.TryParse(s.Length >= 10 ? s[..10] : s, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
                    cell.SetValue(d);
                else if (type is "money" or "number" && decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out var n))
                    cell.SetValue(n);
                else
                {
                    // Luôn ghi dạng văn bản (không thành công thức); chuỗi mở đầu =+-@ gắn cờ quote prefix
                    // để Excel không biến thành công thức khi người dùng sửa ô (chặn Excel injection).
                    cell.SetValue(s);
                    if (s.Length > 0 && "=+-@".Contains(s[0])) cell.Style.IncludeQuotePrefix = true;
                }
                break;
        }
    }

    private static string SheetName(string title)
    {
        var s = new string(title.Where(ch => !"[]:*?/\\".Contains(ch)).ToArray()).Trim();
        return s.Length == 0 ? "Du lieu" : s.Length > 31 ? s[..31] : s;
    }

    /// <summary>Đọc trang đầu: tìm dòng đầu cột (chứa nhiều tiêu đề nhận ra nhất trong 10 dòng đầu), trả về từng dòng theo khoá.</summary>
    public static List<Dictionary<string, string>> ReadTable(Stream stream, IReadOnlyDictionary<string, string[]> headers)
    {
        XLWorkbook wb;
        try { wb = new XLWorkbook(stream); }
        catch (Exception) { throw new ErpException("Không đọc được tệp — hãy dùng tệp Excel .xlsx (tải mẫu ở màn hình)."); }
        using (wb)
        {
            var ws = wb.Worksheets.First();
            var used = ws.RangeUsed() ?? throw new ErpException("Tệp không có dữ liệu.");
            static string Norm(string s) => string.Concat(s.Normalize(System.Text.NormalizationForm.FormD)
                .Where(ch => CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark && char.IsLetterOrDigit(ch)))
                .Replace('đ', 'd').Replace('Đ', 'd').ToLowerInvariant();

            int headerRow = 0; Dictionary<string, int> map = [];
            for (var r = used.FirstRow().RowNumber(); r <= Math.Min(used.LastRow().RowNumber(), used.FirstRow().RowNumber() + 10); r++)
            {
                var found = new Dictionary<string, int>();
                for (var c = 1; c <= used.LastColumn().ColumnNumber(); c++)
                {
                    var text = Norm(ws.Cell(r, c).GetString());
                    if (text.Length == 0) continue;
                    foreach (var (key, names) in headers)
                        if (!found.ContainsKey(key) && names.Any(n => Norm(n) == text)) found[key] = c;
                }
                if (found.Count > map.Count) { map = found; headerRow = r; }
            }
            if (map.Count < 2) throw new ErpException("Không tìm thấy dòng tiêu đề cột — hãy dùng đúng tệp mẫu.");

            var rows = new List<Dictionary<string, string>>();
            for (var r = headerRow + 1; r <= used.LastRow().RowNumber(); r++)
            {
                var d = new Dictionary<string, string>();
                foreach (var (key, c) in map)
                {
                    var cell = ws.Cell(r, c);
                    d[key] = cell.DataType == XLDataType.Number ? cell.GetDouble().ToString(CultureInfo.InvariantCulture) : cell.GetString().Trim();
                }
                if (d.Values.All(string.IsNullOrWhiteSpace)) continue;
                rows.Add(d);
            }
            return rows;
        }
    }

    /// <summary>Một ô khi nhập dữ liệu: chữ, hoặc số / ngày nếu ô Excel có kiểu đó (không phải đoán từ chữ).</summary>
    public sealed record Cell(string Text, decimal? Number, DateTime? Date);

    /// <summary>
    /// Như <see cref="ReadTable"/> nhưng giữ kiểu ô (số / ngày) và số dòng Excel. Dòng tiêu đề: dòng nhận ra nhiều tiêu đề nhất trong 10 dòng đầu.
    /// </summary>
    public static (List<(int Row, Dictionary<string, Cell> Cells)> Rows, HashSet<string> Columns) ReadCells(Stream stream,
        IReadOnlyDictionary<string, string[]> headers, int maxRows, int scanRows = 10)
    {
        XLWorkbook wb;
        try { wb = new XLWorkbook(stream); }
        catch (Exception) { throw new ErpException("Không đọc được tệp — hãy dùng tệp Excel .xlsx (tải mẫu ở màn hình)."); }
        using (wb)
        {
            var ws = wb.Worksheets.First();
            var used = ws.RangeUsed() ?? throw new ErpException("Tệp không có dữ liệu.");
            static string Norm(string s) => string.Concat(s.Normalize(System.Text.NormalizationForm.FormD)
                .Where(ch => CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark && char.IsLetterOrDigit(ch)))
                .Replace('đ', 'd').Replace('Đ', 'd').ToLowerInvariant();
            int headerRow = 0; Dictionary<string, int> map = [];
            for (var r = used.FirstRow().RowNumber(); r <= Math.Min(used.LastRow().RowNumber(), used.FirstRow().RowNumber() + scanRows); r++)
            {
                var found = new Dictionary<string, int>();
                for (var c = 1; c <= used.LastColumn().ColumnNumber(); c++)
                {
                    var text = Norm(ws.Cell(r, c).GetString());
                    if (text.Length == 0) continue;
                    foreach (var (key, names) in headers)
                        if (!found.ContainsKey(key) && names.Any(n => Norm(n) == text)) found[key] = c;
                }
                if (found.Count > map.Count) { map = found; headerRow = r; }
            }
            if (map.Count < 2) throw new ErpException("Không tìm thấy dòng tiêu đề cột — hãy dùng đúng tệp mẫu.");
            if (used.LastRow().RowNumber() - headerRow > maxRows) throw new ErpException($"Mỗi lần nhập tối đa {maxRows:N0} dòng — hãy chia tệp.");
            var rows = new List<(int, Dictionary<string, Cell>)>();
            for (var r = headerRow + 1; r <= used.LastRow().RowNumber(); r++)
            {
                var d = new Dictionary<string, Cell>();
                foreach (var (key, c) in map)
                {
                    var cell = ws.Cell(r, c);
                    d[key] = cell.DataType switch
                    {
                        XLDataType.Number => new Cell(cell.GetDouble().ToString(CultureInfo.InvariantCulture), (decimal)cell.GetDouble(), null),
                        XLDataType.DateTime => new Cell(cell.GetDateTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), null, cell.GetDateTime().Date),
                        XLDataType.Boolean => new Cell(cell.GetBoolean() ? "x" : "", null, null),
                        _ => new Cell(cell.GetString().Trim(), null, null),
                    };
                }
                if (d.Values.All(v => string.IsNullOrWhiteSpace(v.Text))) continue;
                rows.Add((r, d));
            }
            return (rows, map.Keys.ToHashSet());
        }
    }

    /// <summary>Tệp mẫu: một dòng tiêu đề + dòng ví dụ.</summary>
    public static byte[] Template(string sheet, string[] titles, object[][] samples)
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add(sheet);
        for (var c = 0; c < titles.Length; c++)
        {
            ws.Cell(1, c + 1).SetValue(titles[c]);
            ws.Cell(1, c + 1).Style.Font.SetBold().Fill.SetBackgroundColor(XLColor.FromHtml("#E8EFE4")).Alignment.SetWrapText(true);
            ws.Column(c + 1).Width = c == 0 ? 28 : 16;
        }
        for (var r = 0; r < samples.Length; r++)
            for (var c = 0; c < samples[r].Length; c++)
            {
                var cell = ws.Cell(r + 2, c + 1);
                if (samples[r][c] is decimal or int or long) { cell.SetValue(Convert.ToDecimal(samples[r][c])); cell.Style.NumberFormat.Format = "#,##0"; }
                else cell.SetValue(samples[r][c]?.ToString());
            }
        ws.SheetView.FreezeRows(1);
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }
}
