using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Xml;

namespace ScarletSails.Erp.Api.Infrastructure;

/// <summary>
/// Ghi bảng kết xuất ra .xlsx theo luồng (zip + XmlWriter, không dựng cả sổ trong bộ nhớ): bảng vài trăm nghìn dòng chỉ tốn
/// vài chục MB thay vì hàng GB như thư viện dựng mô hình ô. Bố cục giữ như trước: tên đơn vị, tiêu đề gộp ô, dòng phụ đề,
/// đầu cột tô nền, số tiền #,##0, ngày dd/mm/yyyy, dòng tổng, viền ngoài mảnh + viền trong nét chấm, cố định dòng đầu cột,
/// lặp đầu cột khi in, khổ ngang khi nhiều cột, vừa một trang chiều ngang.
/// </summary>
public static class XlsxTableWriter
{
    private const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string Rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const string PkgRel = "http://schemas.openxmlformats.org/package/2006/relationships";
    /// <summary>Excel giữ tối đa 32.767 ký tự mỗi ô.</summary>
    private const int MaxCellText = 32_767;

    private enum Line { None, Hair, Thin }
    private enum Font { Normal, Bold, Title, Italic }
    private enum Fmt { General = 0, Money = 164, Number = 165, Date = 166 }

    private readonly record struct Border(Line Left, Line Right, Line Top, Line Bottom);
    private readonly record struct Xf(Font Font, bool Fill, int Border, Fmt Fmt, bool Center, bool Wrap, bool QuotePrefix);

    /// <summary>Kiểu ô Excel → mã kiểu (s=) dùng lại cho mọi ô giống nhau.</summary>
    private sealed class Styles
    {
        public readonly List<Border> Borders = [new(Line.None, Line.None, Line.None, Line.None)];
        public readonly List<Xf> Xfs = [new(Font.Normal, false, 0, Fmt.General, false, false, false)];
        private readonly Dictionary<Border, int> borderIds = new() { [new(Line.None, Line.None, Line.None, Line.None)] = 0 };
        private readonly Dictionary<Xf, int> xfIds = new() { [new(Font.Normal, false, 0, Fmt.General, false, false, false)] = 0 };

        public int Of(Font font, bool fill, Border border, Fmt fmt, bool center = false, bool wrap = false, bool quotePrefix = false)
        {
            if (!borderIds.TryGetValue(border, out var b))
            {
                b = Borders.Count;
                Borders.Add(border);
                borderIds[border] = b;
            }
            var xf = new Xf(font, fill, b, fmt, center, wrap, quotePrefix);
            if (!xfIds.TryGetValue(xf, out var id))
            {
                id = Xfs.Count;
                Xfs.Add(xf);
                xfIds[xf] = id;
            }
            return id;
        }
    }

    /// <param name="stamp">Dấu người xuất (236) ở chân trang bên trái khi in; null = không ghi.</param>
    public static void Write(Stream output, XlsxRequest req, string? companyName, string? stamp = null)
    {
        var cols = req.Columns;
        var n = cols.Count;
        var title = req.Title ?? "";
        var sheetName = SheetName(title);
        var refs = Enumerable.Range(1, n).Select(ColumnName).ToArray();
        var last = refs[^1];
        var styles = new Styles();
        var rows = req.Rows ?? [];
        var totals = req.Totals is { Count: > 0 } t ? t : null;

        // Số dòng: [tên đơn vị] tiêu đề [phụ đề] dòng trống, đầu cột, dữ liệu, [tổng].
        var titleRow = string.IsNullOrWhiteSpace(companyName) ? 1 : 2;
        var subtitleRow = string.IsNullOrWhiteSpace(req.Subtitle) ? 0 : titleRow + 1;
        var header = (subtitleRow > 0 ? subtitleRow : titleRow) + 2;
        var lastRow = header + rows.Count + (totals is null ? 0 : 1);

        Border Edge(int c, bool top, bool bottom) =>
            new(c == 0 ? Line.Thin : Line.Hair, c == n - 1 ? Line.Thin : Line.Hair, top ? Line.Thin : Line.Hair, bottom ? Line.Thin : Line.Hair);
        static Fmt FmtOf(string? type) => type switch { "money" => Fmt.Money, "number" => Fmt.Number, "date" => Fmt.Date, _ => Fmt.General };

        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            using (var w = Entry(zip, "xl/worksheets/sheet1.xml"))
            {
                w.WriteStartDocument(true);
                w.WriteStartElement("worksheet", Main);
                w.WriteAttributeString("xmlns", "r", null, Rel);
                w.WriteStartElement("sheetPr", Main);
                w.WriteStartElement("pageSetUpPr", Main);
                w.WriteAttributeString("fitToPage", "1");
                w.WriteEndElement();
                w.WriteEndElement();

                w.WriteStartElement("sheetViews", Main);
                w.WriteStartElement("sheetView", Main);
                w.WriteAttributeString("workbookViewId", "0");
                w.WriteStartElement("pane", Main);
                w.WriteAttributeString("ySplit", Inv(header));
                w.WriteAttributeString("topLeftCell", "A" + Inv(header + 1));
                w.WriteAttributeString("activePane", "bottomLeft");
                w.WriteAttributeString("state", "frozen");
                w.WriteEndElement();
                w.WriteStartElement("selection", Main);
                w.WriteAttributeString("pane", "bottomLeft");
                w.WriteAttributeString("activeCell", "A" + Inv(header + 1));
                w.WriteAttributeString("sqref", "A" + Inv(header + 1));
                w.WriteEndElement();
                w.WriteEndElement();
                w.WriteEndElement();

                w.WriteStartElement("sheetFormatPr", Main);
                w.WriteAttributeString("defaultRowHeight", "15");
                w.WriteEndElement();
                w.WriteStartElement("cols", Main);
                for (var c = 0; c < n; c++)
                {
                    w.WriteStartElement("col", Main);
                    w.WriteAttributeString("min", Inv(c + 1));
                    w.WriteAttributeString("max", Inv(c + 1));
                    w.WriteAttributeString("width", Math.Clamp((cols[c].Width ?? 100) / 7.0, 6, 70).ToString("0.##", CultureInfo.InvariantCulture));
                    w.WriteAttributeString("customWidth", "1");
                    w.WriteEndElement();
                }
                w.WriteEndElement();

                w.WriteStartElement("sheetData", Main);
                if (!string.IsNullOrWhiteSpace(companyName))
                {
                    StartRow(w, 1);
                    TextCell(w, "A", "1", styles.Of(Font.Bold, false, default, Fmt.General), companyName);
                    w.WriteEndElement();
                }
                StartRow(w, titleRow);
                TextCell(w, "A", Inv(titleRow), styles.Of(Font.Title, false, default, Fmt.General, center: true), title.ToUpperInvariant());
                w.WriteEndElement();
                if (subtitleRow > 0)
                {
                    StartRow(w, subtitleRow);
                    TextCell(w, "A", Inv(subtitleRow), styles.Of(Font.Italic, false, default, Fmt.General, center: true), req.Subtitle!);
                    w.WriteEndElement();
                }

                var hr = Inv(header);
                StartRow(w, header);
                for (var c = 0; c < n; c++)
                    TextCell(w, refs[c], hr, styles.Of(Font.Bold, true, Edge(c, true, header == lastRow), Fmt.General, center: true, wrap: true), cols[c].Title);
                w.WriteEndElement();

                // Kiểu ô dữ liệu theo cột × (dòng thường / dòng cuối) — tính trước, không tra từ điển từng ô.
                var mid = new int[n];
                var end = new int[n];
                var midQ = new int[n];
                var endQ = new int[n];
                for (var c = 0; c < n; c++)
                {
                    var f = FmtOf(cols[c].Type);
                    mid[c] = styles.Of(Font.Normal, false, Edge(c, false, false), f);
                    end[c] = styles.Of(Font.Normal, false, Edge(c, false, true), f);
                    midQ[c] = styles.Of(Font.Normal, false, Edge(c, false, false), f, quotePrefix: true);
                    endQ[c] = styles.Of(Font.Normal, false, Edge(c, false, true), f, quotePrefix: true);
                }

                var row = header;
                for (var i = 0; i < rows.Count; i++)
                {
                    row++;
                    var r = rows[i] ?? [];
                    var rn = Inv(row);
                    // Dòng cuối dữ liệu có viền dưới đậm (dòng tổng phía sau cũng viền trên đậm).
                    var isLast = i == rows.Count - 1;
                    StartRow(w, row);
                    for (var c = 0; c < n; c++)
                    {
                        var v = c < r.Count ? r[c] : default;
                        WriteValue(w, refs[c], rn, cols[c].Type, v, isLast ? end[c] : mid[c], isLast ? endQ[c] : midQ[c]);
                    }
                    w.WriteEndElement();
                }
                if (totals is not null)
                {
                    row++;
                    var rn = Inv(row);
                    StartRow(w, row);
                    for (var c = 0; c < n; c++)
                    {
                        var v = c < totals.Count ? totals[c] : default;
                        var s = styles.Of(Font.Bold, false, Edge(c, true, true), FmtOf(cols[c].Type));
                        if (c == 0 && v.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) TextCell(w, refs[c], rn, s, "Tổng cộng");
                        else WriteValue(w, refs[c], rn, cols[c].Type, v, s, styles.Of(Font.Bold, false, Edge(c, true, true), FmtOf(cols[c].Type), quotePrefix: true));
                    }
                    w.WriteEndElement();
                }
                w.WriteEndElement(); // sheetData

                if (n > 1)
                {
                    w.WriteStartElement("mergeCells", Main);
                    w.WriteAttributeString("count", subtitleRow > 0 ? "2" : "1");
                    foreach (var mr in subtitleRow > 0 ? new[] { titleRow, subtitleRow } : [titleRow])
                    {
                        w.WriteStartElement("mergeCell", Main);
                        w.WriteAttributeString("ref", $"A{mr}:{last}{mr}");
                        w.WriteEndElement();
                    }
                    w.WriteEndElement();
                }
                w.WriteStartElement("pageMargins", Main);
                w.WriteAttributeString("left", "0.5");
                w.WriteAttributeString("right", "0.5");
                w.WriteAttributeString("top", "0.75");
                w.WriteAttributeString("bottom", "0.75");
                w.WriteAttributeString("header", "0.3");
                w.WriteAttributeString("footer", "0.3");
                w.WriteEndElement();
                w.WriteStartElement("pageSetup", Main);
                w.WriteAttributeString("paperSize", "9");
                w.WriteAttributeString("orientation", n > 7 ? "landscape" : "portrait");
                w.WriteAttributeString("fitToWidth", "1");
                w.WriteAttributeString("fitToHeight", "0");
                w.WriteEndElement();
                // Chân trang khi in: dấu người xuất bên trái, số trang bên phải ("&" trong chữ phải viết "&&").
                w.WriteStartElement("headerFooter", Main);
                w.WriteElementString("oddFooter", Main, (stamp is null ? "" : "&L" + stamp.Replace("&", "&&")) + "&RTrang &P/&N");
                w.WriteEndElement();
                w.WriteEndElement(); // worksheet
            }

            using (var w = Entry(zip, "xl/styles.xml")) WriteStyles(w, styles);

            using (var w = Entry(zip, "xl/workbook.xml"))
            {
                w.WriteStartDocument(true);
                w.WriteStartElement("workbook", Main);
                w.WriteAttributeString("xmlns", "r", null, Rel);
                w.WriteStartElement("bookViews", Main);
                w.WriteElementString("workbookView", Main, "");
                w.WriteEndElement();
                w.WriteStartElement("sheets", Main);
                w.WriteStartElement("sheet", Main);
                w.WriteAttributeString("name", sheetName);
                w.WriteAttributeString("sheetId", "1");
                w.WriteAttributeString("id", Rel, "rId1");
                w.WriteEndElement();
                w.WriteEndElement();
                // In nhiều trang: lặp dòng đầu cột ở đầu mỗi trang.
                w.WriteStartElement("definedNames", Main);
                w.WriteStartElement("definedName", Main);
                w.WriteAttributeString("name", "_xlnm.Print_Titles");
                w.WriteAttributeString("localSheetId", "0");
                w.WriteString($"'{sheetName.Replace("'", "''")}'!${header}:${header}");
                w.WriteEndElement();
                w.WriteEndElement();
                w.WriteEndElement();
            }

            using (var w = Entry(zip, "xl/_rels/workbook.xml.rels"))
            {
                w.WriteStartDocument(true);
                w.WriteStartElement("Relationships", PkgRel);
                Relationship(w, "rId1", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet", "worksheets/sheet1.xml");
                Relationship(w, "rId2", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles", "styles.xml");
                w.WriteEndElement();
            }
            using (var w = Entry(zip, "_rels/.rels"))
            {
                w.WriteStartDocument(true);
                w.WriteStartElement("Relationships", PkgRel);
                Relationship(w, "rId1", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument", "xl/workbook.xml");
                w.WriteEndElement();
            }
            using (var w = Entry(zip, "[Content_Types].xml"))
            {
                const string ct = "http://schemas.openxmlformats.org/package/2006/content-types";
                w.WriteStartDocument(true);
                w.WriteStartElement("Types", ct);
                foreach (var (ext, type) in new[] { ("rels", "application/vnd.openxmlformats-package.relationships+xml"), ("xml", "application/xml") })
                {
                    w.WriteStartElement("Default", ct);
                    w.WriteAttributeString("Extension", ext);
                    w.WriteAttributeString("ContentType", type);
                    w.WriteEndElement();
                }
                foreach (var (part, type) in new[]
                {
                    ("/xl/workbook.xml", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"),
                    ("/xl/worksheets/sheet1.xml", "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"),
                    ("/xl/styles.xml", "application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"),
                })
                {
                    w.WriteStartElement("Override", ct);
                    w.WriteAttributeString("PartName", part);
                    w.WriteAttributeString("ContentType", type);
                    w.WriteEndElement();
                }
                w.WriteEndElement();
            }
        }
    }

    private static void WriteValue(XmlWriter w, string col, string row, string? type, JsonElement v, int style, int quoteStyle)
    {
        switch (v.ValueKind)
        {
            case JsonValueKind.Number:
                NumberCell(w, col, row, style, v.GetRawText());
                return;
            case JsonValueKind.True or JsonValueKind.False:
                if (v.GetBoolean()) TextCell(w, col, row, style, "✓");
                else EmptyCell(w, col, row, style);
                return;
            case JsonValueKind.String:
                var s = v.GetString() ?? "";
                if (type == "date" && DateTime.TryParse(s.Length >= 10 ? s[..10] : s, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
                    NumberCell(w, col, row, style, d.ToOADate().ToString("R", CultureInfo.InvariantCulture));
                else if (type is "money" or "number" && decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out var num))
                    NumberCell(w, col, row, style, num.ToString(CultureInfo.InvariantCulture));
                else if (s.Length == 0)
                    EmptyCell(w, col, row, style);
                else
                    // Luôn ghi dạng văn bản (không thành công thức); chuỗi mở đầu =+-@ gắn cờ quote prefix
                    // để Excel không biến thành công thức khi người dùng sửa ô (chặn Excel injection).
                    TextCell(w, col, row, "=+-@".Contains(s[0]) ? quoteStyle : style, s);
                return;
            default:
                EmptyCell(w, col, row, style);
                return;
        }
    }

    private static void StartRow(XmlWriter w, int row)
    {
        w.WriteStartElement("row", Main);
        w.WriteAttributeString("r", Inv(row));
    }

    private static void CellStart(XmlWriter w, string col, string row, int style)
    {
        w.WriteStartElement("c", Main);
        w.WriteStartAttribute("r");
        w.WriteString(col);
        w.WriteString(row);
        w.WriteEndAttribute();
        if (style != 0) w.WriteAttributeString("s", Inv(style));
    }

    private static void EmptyCell(XmlWriter w, string col, string row, int style)
    {
        CellStart(w, col, row, style);
        w.WriteEndElement();
    }

    private static void NumberCell(XmlWriter w, string col, string row, int style, string value)
    {
        CellStart(w, col, row, style);
        w.WriteElementString("v", Main, value);
        w.WriteEndElement();
    }

    private static void TextCell(XmlWriter w, string col, string row, int style, string text)
    {
        text = CleanText(text);
        CellStart(w, col, row, style);
        w.WriteAttributeString("t", "inlineStr");
        w.WriteStartElement("is", Main);
        w.WriteStartElement("t", Main);
        if (text.Length > 0 && (char.IsWhiteSpace(text[0]) || char.IsWhiteSpace(text[^1]) || text.Contains('\n')))
            w.WriteAttributeString("xml", "space", null, "preserve");
        w.WriteString(text);
        w.WriteEndElement();
        w.WriteEndElement();
        w.WriteEndElement();
    }

    /// <summary>Bỏ ký tự XML không cho phép (ký tự điều khiển, nửa cặp surrogate), cắt ≤ 32.767 ký tự.</summary>
    public static string CleanText(string s)
    {
        var ok = true;
        for (var i = 0; i < s.Length && ok; i++)
        {
            var ch = s[i];
            if (char.IsHighSurrogate(ch) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1])) i++;
            else if (!XmlConvert.IsXmlChar(ch)) ok = false;
        }
        if (!ok)
        {
            var sb = new StringBuilder(s.Length);
            for (var i = 0; i < s.Length; i++)
            {
                var ch = s[i];
                if (char.IsHighSurrogate(ch) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1])) { sb.Append(ch).Append(s[++i]); }
                else if (XmlConvert.IsXmlChar(ch)) sb.Append(ch);
            }
            s = sb.ToString();
        }
        if (s.Length > MaxCellText)
            s = s[..(char.IsHighSurrogate(s[MaxCellText - 1]) ? MaxCellText - 1 : MaxCellText)];
        return s;
    }

    private static void WriteStyles(XmlWriter w, Styles styles)
    {
        w.WriteStartDocument(true);
        w.WriteStartElement("styleSheet", Main);

        w.WriteStartElement("numFmts", Main);
        w.WriteAttributeString("count", "3");
        foreach (var (id, code) in new[] { (Fmt.Money, "#,##0;(#,##0);\"\""), (Fmt.Number, "#,##0.###"), (Fmt.Date, "dd/mm/yyyy") })
        {
            w.WriteStartElement("numFmt", Main);
            w.WriteAttributeString("numFmtId", Inv((int)id));
            w.WriteAttributeString("formatCode", code);
            w.WriteEndElement();
        }
        w.WriteEndElement();

        w.WriteStartElement("fonts", Main);
        w.WriteAttributeString("count", "4");
        foreach (var f in new[] { Font.Normal, Font.Bold, Font.Title, Font.Italic })
        {
            w.WriteStartElement("font", Main);
            if (f is Font.Bold or Font.Title) w.WriteElementString("b", Main, "");
            if (f == Font.Italic) w.WriteElementString("i", Main, "");
            w.WriteStartElement("sz", Main);
            w.WriteAttributeString("val", f == Font.Title ? "14" : "11");
            w.WriteEndElement();
            w.WriteStartElement("name", Main);
            w.WriteAttributeString("val", "Calibri");
            w.WriteEndElement();
            w.WriteStartElement("family", Main);
            w.WriteAttributeString("val", "2");
            w.WriteEndElement();
            w.WriteEndElement();
        }
        w.WriteEndElement();

        w.WriteStartElement("fills", Main);
        w.WriteAttributeString("count", "3");
        foreach (var pattern in new[] { "none", "gray125" })
        {
            w.WriteStartElement("fill", Main);
            w.WriteStartElement("patternFill", Main);
            w.WriteAttributeString("patternType", pattern);
            w.WriteEndElement();
            w.WriteEndElement();
        }
        w.WriteStartElement("fill", Main);
        w.WriteStartElement("patternFill", Main);
        w.WriteAttributeString("patternType", "solid");
        w.WriteStartElement("fgColor", Main);
        w.WriteAttributeString("rgb", "FFE8EFE4");
        w.WriteEndElement();
        w.WriteStartElement("bgColor", Main);
        w.WriteAttributeString("indexed", "64");
        w.WriteEndElement();
        w.WriteEndElement();
        w.WriteEndElement();
        w.WriteEndElement();

        w.WriteStartElement("borders", Main);
        w.WriteAttributeString("count", Inv(styles.Borders.Count));
        foreach (var b in styles.Borders)
        {
            w.WriteStartElement("border", Main);
            foreach (var (side, line) in new[] { ("left", b.Left), ("right", b.Right), ("top", b.Top), ("bottom", b.Bottom) })
            {
                w.WriteStartElement(side, Main);
                if (line != Line.None)
                {
                    w.WriteAttributeString("style", line == Line.Thin ? "thin" : "hair");
                    w.WriteStartElement("color", Main);
                    w.WriteAttributeString("indexed", "64");
                    w.WriteEndElement();
                }
                w.WriteEndElement();
            }
            w.WriteElementString("diagonal", Main, "");
            w.WriteEndElement();
        }
        w.WriteEndElement();

        w.WriteStartElement("cellStyleXfs", Main);
        w.WriteAttributeString("count", "1");
        w.WriteStartElement("xf", Main);
        w.WriteAttributeString("numFmtId", "0");
        w.WriteAttributeString("fontId", "0");
        w.WriteAttributeString("fillId", "0");
        w.WriteAttributeString("borderId", "0");
        w.WriteEndElement();
        w.WriteEndElement();

        w.WriteStartElement("cellXfs", Main);
        w.WriteAttributeString("count", Inv(styles.Xfs.Count));
        foreach (var x in styles.Xfs)
        {
            w.WriteStartElement("xf", Main);
            w.WriteAttributeString("numFmtId", Inv((int)x.Fmt));
            w.WriteAttributeString("fontId", Inv((int)x.Font));
            w.WriteAttributeString("fillId", x.Fill ? "2" : "0");
            w.WriteAttributeString("borderId", Inv(x.Border));
            w.WriteAttributeString("xfId", "0");
            if (x.Fmt != Fmt.General) w.WriteAttributeString("applyNumberFormat", "1");
            if (x.Font != Font.Normal) w.WriteAttributeString("applyFont", "1");
            if (x.Fill) w.WriteAttributeString("applyFill", "1");
            if (x.Border != 0) w.WriteAttributeString("applyBorder", "1");
            if (x.QuotePrefix) w.WriteAttributeString("quotePrefix", "1");
            if (x.Center || x.Wrap)
            {
                w.WriteAttributeString("applyAlignment", "1");
                w.WriteStartElement("alignment", Main);
                if (x.Center) w.WriteAttributeString("horizontal", "center");
                if (x.Wrap) w.WriteAttributeString("wrapText", "1");
                w.WriteEndElement();
            }
            w.WriteEndElement();
        }
        w.WriteEndElement();

        w.WriteStartElement("cellStyles", Main);
        w.WriteAttributeString("count", "1");
        w.WriteStartElement("cellStyle", Main);
        w.WriteAttributeString("name", "Normal");
        w.WriteAttributeString("xfId", "0");
        w.WriteAttributeString("builtinId", "0");
        w.WriteEndElement();
        w.WriteEndElement();

        w.WriteEndElement();
    }

    private static void Relationship(XmlWriter w, string id, string type, string target)
    {
        w.WriteStartElement("Relationship", PkgRel);
        w.WriteAttributeString("Id", id);
        w.WriteAttributeString("Type", type);
        w.WriteAttributeString("Target", target);
        w.WriteEndElement();
    }

    private static XmlWriter Entry(ZipArchive zip, string name)
    {
        var stream = zip.CreateEntry(name, CompressionLevel.Optimal).Open();
        return XmlWriter.Create(stream, new XmlWriterSettings { Encoding = new UTF8Encoding(false), CloseOutput = true });
    }

    private static string Inv(int v) => v.ToString(CultureInfo.InvariantCulture);

    /// <summary>1 → A, 27 → AA.</summary>
    public static string ColumnName(int index)
    {
        var s = "";
        while (index > 0)
        {
            var m = (index - 1) % 26;
            s = (char)('A' + m) + s;
            index = (index - 1) / 26;
        }
        return s;
    }

    public static string SheetName(string title)
    {
        var s = new string(title.Where(ch => !"[]:*?/\\".Contains(ch)).ToArray()).Trim().Trim('\'');
        s = CleanText(s);
        return s.Length == 0 ? "Du lieu" : s.Length > 31 ? s[..31] : s;
    }
}
