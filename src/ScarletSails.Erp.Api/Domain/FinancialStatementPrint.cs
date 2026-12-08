using System.Globalization;
using ClosedXML.Excel;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

public sealed record FsPrintLine(string Code, string Name, int Level, bool Bold, string? Note, decimal? Current, decimal? Previous);

public sealed record FsPrint(string? Company, string? Address, string? TaxCode, string? Director, string? ChiefAccountant,
    string Code, string Title, DateTime From, DateTime To, string CurrentLabel, string PreviousLabel, IReadOnlyList<FsPrintLine> Lines);

/// <summary>
/// In báo cáo tài chính B01/B02/B03 theo bố cục mẫu: đầu trang đơn vị + mẫu số, tên báo cáo, kỳ, bảng Chỉ tiêu – Mã số –
/// Thuyết minh – hai cột số (chỉ tiêu thụt lề theo cấp, số âm trong ngoặc), khối chữ ký người lập / kế toán trưởng / giám đốc.
/// </summary>
public static class FinancialStatementPrint
{
    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");

    public static string FormNo(string code) => code switch { "B01" => "B01 - DN", "B02" => "B02 - DN", _ => "B03 - DN" };

    private static string Period(FsPrint d) => d.Code == "B01"
        ? $"Tại ngày {d.To.ToString("dd'/'MM'/'yyyy", CultureInfo.InvariantCulture)}"
        : $"Từ ngày {d.From.ToString("dd'/'MM'/'yyyy", CultureInfo.InvariantCulture)} đến ngày {d.To.ToString("dd'/'MM'/'yyyy", CultureInfo.InvariantCulture)}";

    public static byte[] Excel(FsPrint d)
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add(d.Code);
        ws.Style.Font.FontName = "Times New Roman";
        ws.Style.Font.FontSize = 11;
        ws.Column(1).Width = 60;
        ws.Column(2).Width = 9;
        ws.Column(3).Width = 11;
        ws.Column(4).Width = 20;
        ws.Column(5).Width = 20;
        var row = 1;
        ws.Cell(row, 1).SetValue(d.Company ?? "").Style.Font.SetBold();
        ws.Range(row, 4, row, 5).Merge().FirstCell().SetValue($"Mẫu số {FormNo(d.Code)}").Style.Font.SetBold().Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
        row++;
        if (!string.IsNullOrWhiteSpace(d.Address)) ws.Cell(row++, 1).SetValue(d.Address);
        if (!string.IsNullOrWhiteSpace(d.TaxCode)) ws.Cell(row++, 1).SetValue($"Mã số thuế: {d.TaxCode}");
        row++;
        ws.Range(row, 1, row, 5).Merge().FirstCell().SetValue(d.Title.ToUpper(Vi)).Style.Font.SetBold().Font.SetFontSize(14).Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
        row++;
        ws.Range(row, 1, row, 5).Merge().FirstCell().SetValue(Period(d)).Style.Font.SetItalic().Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
        row++;
        ws.Cell(row, 5).SetValue("Đơn vị tính: đồng").Style.Font.SetItalic().Alignment.SetHorizontal(XLAlignmentHorizontalValues.Right);
        row++;
        var top = row;
        string[] heads = ["Chỉ tiêu", "Mã số", "Thuyết minh", d.CurrentLabel, d.PreviousLabel];
        for (var c = 0; c < heads.Length; c++) ws.Cell(row, c + 1).SetValue(heads[c]);
        ws.Range(row, 1, row, 5).Style.Font.SetBold().Fill.SetBackgroundColor(XLColor.FromHtml("#F2F2F2"))
            .Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center).Alignment.SetVertical(XLAlignmentVerticalValues.Center).Alignment.SetWrapText();
        ws.Row(row).Height = 32;
        row++;
        for (var c = 0; c < 5; c++) ws.Cell(row, c + 1).SetValue(c + 1);
        ws.Range(row, 1, row, 5).Style.Font.SetItalic().Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
        row++;
        foreach (var l in d.Lines)
        {
            ws.Cell(row, 1).SetValue(l.Name);
            ws.Cell(row, 1).Style.Alignment.SetIndent(l.Level * 2).Alignment.SetWrapText();
            ws.Cell(row, 2).SetValue(l.Code);
            ws.Cell(row, 3).SetValue(l.Note ?? "");
            ws.Range(row, 2, row, 3).Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
            if (l.Current is decimal cur) ws.Cell(row, 4).SetValue(cur);
            if (l.Previous is decimal prev) ws.Cell(row, 5).SetValue(prev);
            ws.Range(row, 4, row, 5).Style.NumberFormat.Format = "#,##0;(#,##0);\"-\"";
            if (l.Bold) ws.Range(row, 1, row, 5).Style.Font.SetBold();
            row++;
        }
        ws.Range(top, 1, row - 1, 5).Style.Border.SetOutsideBorder(XLBorderStyleValues.Thin).Border.SetInsideBorder(XLBorderStyleValues.Thin);
        row++;
        ws.Range(row, 4, row, 5).Merge().FirstCell().SetValue($"Lập, ngày ..... tháng ..... năm {d.To.Year}").Style.Font.SetItalic()
            .Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
        row++;
        (int Col, string Role, string? Name)[] signers = [(1, "Người lập biểu", null), (2, "Kế toán trưởng", d.ChiefAccountant), (4, "Giám đốc", d.Director)];
        foreach (var (col, role, name) in signers)
        {
            var span = col == 2 ? 2 : col == 4 ? 2 : 1;
            ws.Range(row, col, row, col + span - 1).Merge().FirstCell().SetValue(role).Style.Font.SetBold().Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
            ws.Range(row + 1, col, row + 1, col + span - 1).Merge().FirstCell().SetValue(col == 4 ? "(Ký, họ tên, đóng dấu)" : "(Ký, họ tên)")
                .Style.Font.SetItalic().Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
            if (!string.IsNullOrWhiteSpace(name))
                ws.Range(row + 5, col, row + 5, col + span - 1).Merge().FirstCell().SetValue(name).Style.Font.SetBold().Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
        }
        ws.PageSetup.PaperSize = XLPaperSize.A4Paper;
        ws.PageSetup.FitToPages(1, 0);
        ws.PageSetup.SetRowsToRepeatAtTop(top, top);
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    public static byte[] Pdf(FsPrint d)
    {
        var doc = Infrastructure.Pdf.NewDocument(d.Title);
        doc.Styles[StyleNames.Normal]!.Font.Size = 9;
        var sec = Infrastructure.Pdf.AddPage(doc, false);
        var foot = sec.Footers.Primary.AddParagraph();
        foot.Format.Font.Size = 7.5;
        foot.Format.Alignment = ParagraphAlignment.Right;
        foot.AddText("Trang ");
        foot.AddPageField();
        foot.AddText("/");
        foot.AddNumPagesField();

        var head = sec.AddTable();
        head.AddColumn(Unit.FromCentimeter(12.6));
        head.AddColumn(Unit.FromCentimeter(6));
        var hr = head.AddRow();
        hr.Cells[0].AddParagraph().AddFormattedText(d.Company ?? "", TextFormat.Bold);
        if (!string.IsNullOrWhiteSpace(d.Address)) hr.Cells[0].AddParagraph(d.Address);
        if (!string.IsNullOrWhiteSpace(d.TaxCode)) hr.Cells[0].AddParagraph($"Mã số thuế: {d.TaxCode}");
        var form = hr.Cells[1].AddParagraph();
        form.AddFormattedText($"Mẫu số {FormNo(d.Code)}", TextFormat.Bold);
        form.Format.Alignment = ParagraphAlignment.Center;

        var title = sec.AddParagraph(d.Title.ToUpper(Vi));
        title.Format.Font.Size = 14;
        title.Format.Font.Bold = true;
        title.Format.Alignment = ParagraphAlignment.Center;
        title.Format.SpaceBefore = Unit.FromPoint(12);
        var period = sec.AddParagraph(Period(d));
        period.Format.Alignment = ParagraphAlignment.Center;
        period.Format.Font.Italic = true;
        var unit = sec.AddParagraph("Đơn vị tính: đồng");
        unit.Format.Alignment = ParagraphAlignment.Right;
        unit.Format.Font.Italic = true;
        unit.Format.SpaceAfter = Unit.FromPoint(4);

        var t = sec.AddTable();
        t.Borders.Width = 0.5;
        t.LeftPadding = t.RightPadding = Unit.FromPoint(3);
        t.TopPadding = t.BottomPadding = Unit.FromPoint(1.5);
        double[] mm = [84, 14, 18, 35, 35];
        for (var i = 0; i < mm.Length; i++)
            t.AddColumn(Unit.FromMillimeter(mm[i])).Format.Alignment = i == 0 ? ParagraphAlignment.Left : i < 3 ? ParagraphAlignment.Center : ParagraphAlignment.Right;
        var th = t.AddRow();
        th.HeadingFormat = true;
        th.Format.Font.Bold = true;
        th.Shading.Color = new Color(242, 242, 242);
        th.VerticalAlignment = VerticalAlignment.Center;
        string[] heads = ["Chỉ tiêu", "Mã số", "Thuyết minh", d.CurrentLabel, d.PreviousLabel];
        for (var i = 0; i < heads.Length; i++) th.Cells[i].AddParagraph(heads[i]).Format.Alignment = ParagraphAlignment.Center;
        var tn = t.AddRow();
        tn.HeadingFormat = true;
        tn.Format.Font.Italic = true;
        for (var i = 0; i < 5; i++) tn.Cells[i].AddParagraph((i + 1).ToString(CultureInfo.InvariantCulture)).Format.Alignment = ParagraphAlignment.Center;
        foreach (var l in d.Lines)
        {
            var r = t.AddRow();
            if (l.Bold) r.Format.Font.Bold = true;
            r.Cells[0].AddParagraph(l.Name).Format.LeftIndent = Unit.FromPoint(l.Level * 10);
            r.Cells[1].AddParagraph(l.Code);
            r.Cells[2].AddParagraph(l.Note ?? "");
            r.Cells[3].AddParagraph(l.Code.Length == 0 ? "" : FinancialNotesExport.Money(l.Current));
            r.Cells[4].AddParagraph(l.Code.Length == 0 ? "" : FinancialNotesExport.Money(l.Previous));
        }

        var date = sec.AddParagraph($"Lập, ngày ..... tháng ..... năm {d.To.Year}");
        date.Format.Alignment = ParagraphAlignment.Right;
        date.Format.Font.Italic = true;
        date.Format.SpaceBefore = Unit.FromPoint(14);
        var sign = sec.AddTable();
        for (var i = 0; i < 3; i++) sign.AddColumn(Unit.FromMillimeter(62));
        var s1 = sign.AddRow();
        var s2 = sign.AddRow();
        var s3 = sign.AddRow();
        s3.TopPadding = Unit.FromPoint(46);
        (string Role, string? Name)[] who = [("Người lập biểu", null), ("Kế toán trưởng", d.ChiefAccountant), ("Giám đốc", d.Director)];
        for (var i = 0; i < 3; i++)
        {
            var p = s1.Cells[i].AddParagraph();
            p.AddFormattedText(who[i].Role, TextFormat.Bold);
            p.Format.Alignment = ParagraphAlignment.Center;
            var q = s2.Cells[i].AddParagraph(i == 2 ? "(Ký, họ tên, đóng dấu)" : "(Ký, họ tên)");
            q.Format.Alignment = ParagraphAlignment.Center;
            q.Format.Font.Italic = true;
            var n = s3.Cells[i].AddParagraph(who[i].Name ?? "");
            n.Format.Alignment = ParagraphAlignment.Center;
            n.Format.Font.Bold = true;
        }
        return Infrastructure.Pdf.Render(doc);
    }
}
