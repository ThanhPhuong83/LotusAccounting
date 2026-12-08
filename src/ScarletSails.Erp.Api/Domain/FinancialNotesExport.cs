using System.Globalization;
using ClosedXML.Excel;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Một phần thuyết minh bằng lời; After = đặt sau các bảng số liệu.</summary>
public sealed record NoteText(string Key, string No, string Title, string Content, bool IsDefault, bool After);

public sealed record NotesDocument(string? Company, string? Address, string? TaxCode, DateTime From, DateTime To,
    IReadOnlyList<NoteText> Texts, IReadOnlyList<NoteSection> Sections);

/// <summary>Kết xuất thuyết minh BCTC (B09) theo bố cục mẫu: đầu trang, phần lời I–IV, phần V các bảng số liệu, phần VI, chữ ký.</summary>
public static class FinancialNotesExport
{
    public const string Title = "Thuyết minh báo cáo tài chính";
    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");

    private static string Period(NotesDocument d)
        => $"Từ ngày {d.From.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)} đến ngày {d.To.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)}";
    private static IEnumerable<string> Lines(string content) => content.Replace("\r\n", "\n").Split('\n');

    /// <summary>Số kiểu báo cáo tài chính: âm trong ngoặc, 0 là "-".</summary>
    public static string Money(decimal? v) => v is null ? "" : v < 0 ? $"({Pdf.Money(-v.Value)})" : v == 0 ? "-" : Pdf.Money(v.Value);

    // ================================================================ Excel

    public static byte[] Excel(NotesDocument d)
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("B09-DN");
        var width = Math.Max(2, d.Sections.Max(s => (int?)s.Columns.Length) ?? 2);
        var last = width + 1;
        ws.Column(1).Width = 52;
        for (var c = 2; c <= last; c++) ws.Column(c).Width = 17;
        ws.Style.Font.FontName = "Times New Roman";
        ws.Style.Font.FontSize = 11;

        var row = 1;
        ws.Cell(row, 1).SetValue(d.Company ?? "").Style.Font.SetBold();
        ws.Cell(row, last).SetValue("Mẫu số B09-DN").Style.Font.SetBold().Alignment.SetHorizontal(XLAlignmentHorizontalValues.Right);
        row++;
        if (!string.IsNullOrWhiteSpace(d.Address)) ws.Cell(row++, 1).SetValue(d.Address);
        if (!string.IsNullOrWhiteSpace(d.TaxCode)) ws.Cell(row++, 1).SetValue($"Mã số thuế: {d.TaxCode}");
        row++;
        Merge(row, Title.ToUpper(Vi)).Style.Font.SetBold().Font.SetFontSize(14).Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
        row++;
        Merge(row, Period(d)).Style.Font.SetItalic().Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
        row += 2;

        IXLRange Merge(int r, string text)
        {
            var range = ws.Range(r, 1, r, last).Merge();
            range.FirstCell().SetValue(text);
            return range;
        }
        void Part(string no, string title)
        {
            Merge(row, $"{no}. {title.ToUpper(Vi)}").Style.Font.SetBold();
            row++;
        }
        void Texts(bool after)
        {
            foreach (var t in d.Texts.Where(t => t.After == after))
            {
                Part(t.No, t.Title);
                foreach (var line in Lines(t.Content))
                {
                    var r = Merge(row, line);
                    r.Style.Alignment.SetWrapText().Alignment.SetVertical(XLAlignmentVerticalValues.Top);
                    // Ô gộp không tự giãn dòng: ước lượng số dòng theo độ dài chữ.
                    ws.Row(row).Height = 15 * Math.Max(1, Math.Ceiling(line.Length / (52 + 17.0 * width) * 1.15));
                    row++;
                }
                row++;
            }
        }

        Texts(false);
        Part(FinancialNotes.TablesPartNo, FinancialNotes.TablesPartTitle);
        row++;
        foreach (var s in d.Sections)
        {
            ws.Cell(row++, 1).SetValue($"{s.No}. {s.Title}").Style.Font.SetBold();
            var head = ws.Range(row, 1, row, s.Columns.Length + 1);
            ws.Cell(row, 1).SetValue("Chỉ tiêu");
            for (var c = 0; c < s.Columns.Length; c++) ws.Cell(row, c + 2).SetValue(s.Columns[c]);
            head.Style.Font.SetBold().Fill.SetBackgroundColor(XLColor.FromHtml("#F2F2F2"))
                .Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center).Alignment.SetVertical(XLAlignmentVerticalValues.Center).Alignment.SetWrapText();
            var top = row;
            row++;
            foreach (var r in s.Rows)
            {
                var cell = ws.Cell(row, 1);
                cell.SetValue(r.Label);
                cell.Style.Alignment.SetIndent(r.Level * 2);
                for (var c = 0; c < r.Values.Length; c++)
                {
                    var v = ws.Cell(row, c + 2);
                    if (r.Values[c] is decimal x) v.SetValue(x);
                    v.Style.NumberFormat.Format = "#,##0;(#,##0);\"-\"";
                }
                if (r.Bold) ws.Range(row, 1, row, s.Columns.Length + 1).Style.Font.SetBold();
                row++;
            }
            var table = ws.Range(top, 1, row - 1, s.Columns.Length + 1);
            table.Style.Border.SetOutsideBorder(XLBorderStyleValues.Thin).Border.SetInsideBorder(XLBorderStyleValues.Thin);
            if (s.Note is not null) ws.Cell(row++, 1).SetValue(s.Note).Style.Font.SetItalic();
            row++;
        }
        Texts(true);
        Signatures(ws, row + 1, last, d.To);

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    private static void Signatures(IXLWorksheet ws, int row, int last, DateTime to)
    {
        ws.Cell(row, last).SetValue($"Lập, ngày ..... tháng ..... năm {to.Year}").Style.Font.SetItalic().Alignment.SetHorizontal(XLAlignmentHorizontalValues.Right);
        row++;
        var mid = Math.Max(2, (last + 1) / 2);
        foreach (var (col, title) in new[] { (1, "Người lập biểu"), (mid, "Kế toán trưởng"), (last, "Giám đốc") })
        {
            ws.Cell(row, col).SetValue(title).Style.Font.SetBold().Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
            ws.Cell(row + 1, col).SetValue(col == last ? "(Ký, họ tên, đóng dấu)" : "(Ký, họ tên)").Style.Font.SetItalic().Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
        }
    }

    // ================================================================ PDF

    public static byte[] PdfFile(NotesDocument d)
    {
        var doc = Pdf.NewDocument(Title);
        doc.Styles[StyleNames.Normal]!.Font.Size = 9;
        var sec = Pdf.AddPage(doc, false);
        Footer(sec);

        var head = sec.AddTable();
        head.AddColumn(Unit.FromCentimeter(12.6));
        head.AddColumn(Unit.FromCentimeter(6));
        var hr = head.AddRow();
        var left = hr.Cells[0].AddParagraph();
        left.AddFormattedText(d.Company ?? "", TextFormat.Bold);
        if (!string.IsNullOrWhiteSpace(d.Address)) hr.Cells[0].AddParagraph(d.Address);
        if (!string.IsNullOrWhiteSpace(d.TaxCode)) hr.Cells[0].AddParagraph($"Mã số thuế: {d.TaxCode}");
        var form = hr.Cells[1].AddParagraph();
        form.AddFormattedText("Mẫu số B09-DN", TextFormat.Bold);
        form.Format.Alignment = ParagraphAlignment.Right;

        var title = sec.AddParagraph(Title.ToUpper(Vi));
        title.Format.Font.Size = 14;
        title.Format.Font.Bold = true;
        title.Format.Alignment = ParagraphAlignment.Center;
        title.Format.SpaceBefore = Unit.FromPoint(12);
        var period = sec.AddParagraph(Period(d) + " · Đơn vị tính: đồng");
        period.Format.Alignment = ParagraphAlignment.Center;
        period.Format.Font.Italic = true;
        period.Format.SpaceAfter = Unit.FromPoint(8);

        void Part(Section s, string no, string text)
        {
            var p = s.AddParagraph($"{no}. {text.ToUpper(Vi)}");
            p.Format.Font.Bold = true;
            p.Format.SpaceBefore = Unit.FromPoint(8);
            p.Format.SpaceAfter = Unit.FromPoint(3);
            p.Format.KeepWithNext = true;
        }
        void Texts(Section s, bool after)
        {
            foreach (var t in d.Texts.Where(t => t.After == after))
            {
                Part(s, t.No, t.Title);
                foreach (var line in Lines(t.Content))
                {
                    var p = s.AddParagraph(line);
                    p.Format.SpaceAfter = Unit.FromPoint(2);
                    p.Format.Alignment = ParagraphAlignment.Justify;
                }
            }
        }

        Texts(sec, false);
        Part(sec, FinancialNotes.TablesPartNo, FinancialNotes.TablesPartTitle);
        var cur = sec;
        var curWide = false;
        foreach (var s in d.Sections)
        {
            // Bảng nhiều cột (biến động vốn chủ sở hữu) in khổ ngang, xong quay lại khổ dọc.
            var wide = s.Columns.Length > 4;
            if (wide != curWide)
            {
                cur = Pdf.AddPage(doc, wide);
                Footer(cur);
                curWide = wide;
            }
            NoteTable(cur, s, wide ? 297 : 210);
        }
        if (curWide)
        {
            cur = Pdf.AddPage(doc, false);
            Footer(cur);
        }
        Texts(cur, true);

        var date = cur.AddParagraph($"Lập, ngày ..... tháng ..... năm {d.To.Year}");
        date.Format.Alignment = ParagraphAlignment.Right;
        date.Format.Font.Italic = true;
        date.Format.SpaceBefore = Unit.FromPoint(16);
        var sign = cur.AddTable();
        for (var i = 0; i < 3; i++) sign.AddColumn(Unit.FromCentimeter(6.2));
        var r1 = sign.AddRow();
        var r2 = sign.AddRow();
        string[] who = ["Người lập biểu", "Kế toán trưởng", "Giám đốc"];
        for (var i = 0; i < 3; i++)
        {
            var p = r1.Cells[i].AddParagraph();
            p.AddFormattedText(who[i], TextFormat.Bold);
            p.Format.Alignment = ParagraphAlignment.Center;
            var q = r2.Cells[i].AddParagraph(i == 2 ? "(Ký, họ tên, đóng dấu)" : "(Ký, họ tên)");
            q.Format.Alignment = ParagraphAlignment.Center;
            q.Format.Font.Italic = true;
        }
        return Pdf.Render(doc);
    }

    private static void NoteTable(Section sec, NoteSection s, double pageMm)
    {
        var h = sec.AddParagraph($"{s.No}. {s.Title}");
        h.Format.Font.Bold = true;
        h.Format.SpaceBefore = Unit.FromPoint(8);
        h.Format.SpaceAfter = Unit.FromPoint(3);
        h.Format.KeepWithNext = true;

        var avail = pageMm - 24;
        var labelMm = s.Columns.Length > 4 ? 44 : 80;
        var valueMm = (avail - labelMm) / s.Columns.Length;
        var t = sec.AddTable();
        t.Borders.Width = 0.5;
        t.LeftPadding = t.RightPadding = Unit.FromPoint(3);
        t.TopPadding = t.BottomPadding = Unit.FromPoint(1.5);
        t.Format.Font.Size = s.Columns.Length > 6 ? 7 : 8.5;
        t.AddColumn(Unit.FromMillimeter(labelMm));
        for (var c = 0; c < s.Columns.Length; c++) t.AddColumn(Unit.FromMillimeter(valueMm)).Format.Alignment = ParagraphAlignment.Right;
        var hr = t.AddRow();
        hr.HeadingFormat = true;
        hr.Format.Font.Bold = true;
        hr.Shading.Color = new Color(242, 242, 242);
        hr.VerticalAlignment = VerticalAlignment.Center;
        hr.Cells[0].AddParagraph("Chỉ tiêu").Format.Alignment = ParagraphAlignment.Center;
        for (var c = 0; c < s.Columns.Length; c++) hr.Cells[c + 1].AddParagraph(s.Columns[c]).Format.Alignment = ParagraphAlignment.Center;
        foreach (var r in s.Rows)
        {
            var row = t.AddRow();
            if (r.Bold) row.Format.Font.Bold = true;
            var label = row.Cells[0].AddParagraph(r.Label);
            label.Format.LeftIndent = Unit.FromPoint(r.Level * 10);
            for (var c = 0; c < r.Values.Length && c < s.Columns.Length; c++) row.Cells[c + 1].AddParagraph(Money(r.Values[c]));
        }
        if (s.Rows.Count == 0)
        {
            var row = t.AddRow();
            row.Cells[0].MergeRight = s.Columns.Length;
            row.Cells[0].AddParagraph("Không có số liệu.").Format.Font.Italic = true;
        }
        if (s.Note is not null)
        {
            var n = sec.AddParagraph(s.Note);
            n.Format.Font.Italic = true;
            n.Format.Font.Size = 8;
        }
    }

    private static void Footer(Section sec)
    {
        var foot = sec.Footers.Primary.AddParagraph();
        foot.Format.Font.Size = 7.5;
        foot.Format.Alignment = ParagraphAlignment.Right;
        foot.AddText("Trang ");
        foot.AddPageField();
        foot.AddText("/");
        foot.AddNumPagesField();
    }
}
