using System.Globalization;
using ClosedXML.Excel;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;
using static ScarletSails.Erp.Api.Features.TaxCitAnnualEndpoints;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// In bộ hồ sơ quyết toán thuế TNDN (bản nháp): tờ khai 03/TNDN, phụ lục 03-1A (kết quả kinh doanh), phụ lục 03-2A (chuyển lỗ).
/// Excel: mỗi mẫu một trang tính; PDF: mỗi mẫu một trang, đóng dấu chìm "BẢN NHÁP".
/// </summary>
internal static class CitAnnualPrint
{
    internal sealed record Dossier(string? Company, string? Address, string? TaxCode, string? Director, int Year,
        IReadOnlyList<FormLine> Form, IReadOnlyList<FormLine> Appendix1A, IReadOnlyList<LossLine> Losses, RelatedPartyPrint.Data? Rpt = null);

    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");
    private const string Draft = "Bản nháp để đối chiếu — khai và nộp chính thức qua phần mềm hỗ trợ kê khai của cơ quan thuế.";
    private const string Signer = "NGƯỜI NỘP THUẾ hoặc ĐẠI DIỆN HỢP PHÁP CỦA NGƯỜI NỘP THUẾ";
    private const string SignHint = "(Chữ ký, ghi rõ họ tên; chức vụ và đóng dấu (nếu có))";

    private sealed record Part(string Sheet, string FormNo, string Title);

    private static readonly Part FormPart = new("03-TNDN", "03/TNDN", "Tờ khai quyết toán thuế thu nhập doanh nghiệp");
    private static readonly Part KqkdPart = new("03-1A", "03-1A/TNDN", "Phụ lục kết quả hoạt động sản xuất, kinh doanh");
    private static readonly Part LossPart = new("03-2A", "03-2A/TNDN", "Phụ lục chuyển lỗ từ hoạt động sản xuất, kinh doanh");

    private static readonly string[] LossHeads =
    [
        "STT", "Năm phát sinh lỗ", "Số lỗ phát sinh", "Số lỗ đã chuyển trong các kỳ tính thuế trước", "Số lỗ được chuyển trong kỳ tính thuế này",
        "Số lỗ còn được chuyển sang các kỳ tính thuế sau", "Chuyển đến hết năm",
    ];

    private static string Code(FormLine l, bool form) => form && l.Level == 0 ? l.Code : $"[{l.Code}]";

    // ================================================================ Excel

    public static byte[] Excel(Dossier d)
    {
        using var wb = new XLWorkbook();
        FormSheet(wb, d, FormPart, d.Form, true);
        FormSheet(wb, d, KqkdPart, d.Appendix1A, false);
        LossSheet(wb, d);
        if (d.Rpt is { } rpt) RelatedPartyPrint.AddSheet(wb, rpt);
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    private static int SheetHead(IXLWorksheet ws, Dossier d, Part p, int cols)
    {
        ws.Style.Font.FontName = "Times New Roman";
        ws.Style.Font.FontSize = 11;
        var row = 1;
        ws.Range(row, cols - 1, row, cols).Merge().FirstCell().SetValue($"Mẫu số {p.FormNo}").Style.Font.SetBold()
            .Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
        ws.Cell(row++, 1).SetValue(d.Company ?? "").Style.Font.SetBold();
        if (!string.IsNullOrWhiteSpace(d.TaxCode)) ws.Cell(row++, 1).SetValue($"Mã số thuế: {d.TaxCode}");
        if (!string.IsNullOrWhiteSpace(d.Address)) ws.Cell(row++, 1).SetValue(d.Address);
        row++;
        ws.Range(row, 1, row, cols).Merge().FirstCell().SetValue(p.Title.ToUpper(Vi)).Style.Font.SetBold().Font.SetFontSize(14)
            .Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
        row++;
        ws.Range(row, 1, row, cols).Merge().FirstCell().SetValue($"Kỳ tính thuế: năm {d.Year}").Style.Font.SetItalic()
            .Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
        row++;
        ws.Range(row, 1, row, cols).Merge().FirstCell().SetValue(Draft).Style.Font.SetItalic().Font.SetFontColor(XLColor.FromHtml("#B42318"))
            .Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
        row++;
        ws.Cell(row, cols).SetValue("Đơn vị tiền: đồng Việt Nam").Style.Font.SetItalic().Alignment.SetHorizontal(XLAlignmentHorizontalValues.Right);
        return row + 1;
    }

    private static void SheetFoot(IXLWorksheet ws, Dossier d, int row, int cols)
    {
        row++;
        ws.Range(row, cols - 1, row, cols).Merge().FirstCell().SetValue($"......, ngày ..... tháng ..... năm {d.Year + 1}").Style.Font.SetItalic()
            .Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
        row++;
        var signer = ws.Range(row, cols - 1, row, cols).Merge().FirstCell();
        signer.SetValue(Signer).Style.Font.SetBold().Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center).Alignment.SetWrapText();
        ws.Row(row).Height = 30;
        ws.Range(row + 1, cols - 1, row + 1, cols).Merge().FirstCell().SetValue(SignHint).Style.Font.SetItalic()
            .Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center).Alignment.SetWrapText();
        ws.Row(row + 1).Height = 30;
        if (!string.IsNullOrWhiteSpace(d.Director))
            ws.Range(row + 6, cols - 1, row + 6, cols).Merge().FirstCell().SetValue(d.Director).Style.Font.SetBold()
                .Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
        ws.PageSetup.PaperSize = XLPaperSize.A4Paper;
        ws.PageSetup.FitToPages(1, 0);
    }

    private static void FormSheet(XLWorkbook wb, Dossier d, Part p, IReadOnlyList<FormLine> lines, bool form)
    {
        var ws = wb.Worksheets.Add(p.Sheet);
        ws.Column(1).Width = 70;
        ws.Column(2).Width = 12;
        ws.Column(3).Width = 22;
        var row = SheetHead(ws, d, p, 3);
        var top = row;
        string[] heads = ["Chỉ tiêu", "Mã chỉ tiêu", "Số tiền"];
        for (var c = 0; c < heads.Length; c++) ws.Cell(row, c + 1).SetValue(heads[c]);
        ws.Range(row, 1, row, 3).Style.Font.SetBold().Fill.SetBackgroundColor(XLColor.FromHtml("#F2F2F2"))
            .Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center).Alignment.SetVertical(XLAlignmentVerticalValues.Center);
        row++;
        foreach (var l in lines)
        {
            ws.Cell(row, 1).SetValue(l.Name);
            ws.Cell(row, 1).Style.Alignment.SetIndent(l.Level * 2).Alignment.SetWrapText();
            ws.Cell(row, 2).SetValue(Code(l, form)).Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
            if (l.Value is decimal v)
            {
                ws.Cell(row, 3).SetValue(v);
                ws.Cell(row, 3).Style.NumberFormat.Format = l.IsRate ? "0.##\"%\"" : "#,##0;(#,##0);\"-\"";
            }
            if (l.Bold) ws.Range(row, 1, row, 3).Style.Font.SetBold();
            row++;
        }
        ws.Range(top, 1, row - 1, 3).Style.Border.SetOutsideBorder(XLBorderStyleValues.Thin).Border.SetInsideBorder(XLBorderStyleValues.Thin);
        ws.PageSetup.SetRowsToRepeatAtTop(top, top);
        SheetFoot(ws, d, row, 3);
    }

    private static void LossSheet(XLWorkbook wb, Dossier d)
    {
        var ws = wb.Worksheets.Add(LossPart.Sheet);
        double[] widths = [6, 12, 18, 20, 20, 20, 12];
        for (var c = 0; c < widths.Length; c++) ws.Column(c + 1).Width = widths[c];
        var row = SheetHead(ws, d, LossPart, widths.Length);
        var top = row;
        for (var c = 0; c < LossHeads.Length; c++) ws.Cell(row, c + 1).SetValue(LossHeads[c]);
        ws.Range(row, 1, row, widths.Length).Style.Font.SetBold().Fill.SetBackgroundColor(XLColor.FromHtml("#F2F2F2"))
            .Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center).Alignment.SetVertical(XLAlignmentVerticalValues.Center).Alignment.SetWrapText();
        ws.Row(row).Height = 46;
        row++;
        for (var c = 0; c < widths.Length; c++) ws.Cell(row, c + 1).SetValue($"({c + 1})");
        ws.Range(row, 1, row, widths.Length).Style.Font.SetItalic().Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
        row++;
        var first = row;
        var stt = 0;
        foreach (var l in d.Losses)
        {
            ws.Cell(row, 1).SetValue(++stt);
            ws.Cell(row, 2).SetValue(l.LossYear);
            ws.Cell(row, 3).SetValue(l.Amount);
            ws.Cell(row, 4).SetValue(l.UsedBefore);
            ws.Cell(row, 5).SetValue(l.UsedThisYear);
            ws.Cell(row, 6).SetValue(l.Remaining);
            ws.Cell(row, 7).SetValue(l.LastYear);
            row++;
        }
        ws.Cell(row, 2).SetValue("Tổng cộng");
        ws.Cell(row, 3).SetValue(d.Losses.Sum(l => l.Amount));
        ws.Cell(row, 4).SetValue(d.Losses.Sum(l => l.UsedBefore));
        ws.Cell(row, 5).SetValue(d.Losses.Sum(l => l.UsedThisYear));
        ws.Cell(row, 6).SetValue(d.Losses.Sum(l => l.Remaining));
        ws.Range(row, 1, row, widths.Length).Style.Font.SetBold();
        ws.Range(first, 1, row, 2).Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
        ws.Range(first, 7, row, 7).Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
        ws.Range(first, 3, row, 6).Style.NumberFormat.Format = "#,##0;(#,##0);\"-\"";
        ws.Range(top, 1, row, widths.Length).Style.Border.SetOutsideBorder(XLBorderStyleValues.Thin).Border.SetInsideBorder(XLBorderStyleValues.Thin);
        SheetFoot(ws, d, row + 1, widths.Length);
    }

    // ================================================================ PDF

    public static byte[] Pdf(Dossier d)
    {
        var doc = Infrastructure.Pdf.NewDocument($"Quyết toán thuế TNDN năm {d.Year}");
        doc.Styles[StyleNames.Normal]!.Font.Size = 9;
        FormPage(doc, d, FormPart, d.Form, true);
        FormPage(doc, d, KqkdPart, d.Appendix1A, false);
        LossPage(doc, d);
        if (d.Rpt is { } rpt) RelatedPartyPrint.AddPages(doc, rpt);
        return Infrastructure.Pdf.Render(doc, pdf => Infrastructure.Pdf.Watermark(pdf, "BẢN NHÁP"));
    }

    private static Section PageHead(Document doc, Dossier d, Part p, bool landscape)
    {
        var sec = Infrastructure.Pdf.AddPage(doc, landscape);
        sec.PageSetup.StartingNumber = 1; // đánh số trang riêng từng mẫu
        var foot = sec.Footers.Primary.AddParagraph();
        foot.Format.Font.Size = 7.5;
        foot.Format.Alignment = ParagraphAlignment.Right;
        foot.AddText($"Mẫu {p.FormNo} — trang ");
        foot.AddPageField();
        foot.AddText("/");
        foot.AddSectionPagesField();

        var width = landscape ? 27.3 : 18.6;
        var head = sec.AddTable();
        head.AddColumn(Unit.FromCentimeter(width - 6));
        head.AddColumn(Unit.FromCentimeter(6));
        var hr = head.AddRow();
        hr.Cells[0].AddParagraph().AddFormattedText(d.Company ?? "", TextFormat.Bold);
        if (!string.IsNullOrWhiteSpace(d.TaxCode)) hr.Cells[0].AddParagraph($"Mã số thuế: {d.TaxCode}");
        if (!string.IsNullOrWhiteSpace(d.Address)) hr.Cells[0].AddParagraph(d.Address);
        var form = hr.Cells[1].AddParagraph();
        form.AddFormattedText($"Mẫu số {p.FormNo}", TextFormat.Bold);
        form.Format.Alignment = ParagraphAlignment.Center;

        var title = sec.AddParagraph(p.Title.ToUpper(Vi));
        title.Format.Font.Size = 13;
        title.Format.Font.Bold = true;
        title.Format.Alignment = ParagraphAlignment.Center;
        title.Format.SpaceBefore = Unit.FromPoint(10);
        var period = sec.AddParagraph($"Kỳ tính thuế: năm {d.Year}");
        period.Format.Alignment = ParagraphAlignment.Center;
        period.Format.Font.Italic = true;
        var draft = sec.AddParagraph(Draft);
        draft.Format.Alignment = ParagraphAlignment.Center;
        draft.Format.Font.Italic = true;
        draft.Format.Font.Size = 8;
        draft.Format.Font.Color = new Color(180, 35, 24);
        var unit = sec.AddParagraph("Đơn vị tiền: đồng Việt Nam");
        unit.Format.Alignment = ParagraphAlignment.Right;
        unit.Format.Font.Italic = true;
        unit.Format.SpaceAfter = Unit.FromPoint(4);
        return sec;
    }

    private static void PageFoot(Section sec, Dossier d, bool landscape)
    {
        var width = landscape ? 273 : 186;
        var sign = sec.AddTable();
        sign.AddColumn(Unit.FromMillimeter(width - 90));
        sign.AddColumn(Unit.FromMillimeter(90));
        string[] texts = [$"......, ngày ..... tháng ..... năm {d.Year + 1}", Signer, SignHint, d.Director ?? ""];
        for (var i = 0; i < texts.Length; i++)
        {
            var r = sign.AddRow();
            if (i == 0) r.TopPadding = Unit.FromPoint(12);
            if (i == 3) r.TopPadding = Unit.FromPoint(46);
            var p = r.Cells[1].AddParagraph(texts[i]);
            p.Format.Alignment = ParagraphAlignment.Center;
            p.Format.Font.Italic = i is 0 or 2;
            p.Format.Font.Bold = i is 1 or 3;
        }
    }

    private static Table NewTable(Section sec, double[] mm, string[] heads)
    {
        var t = sec.AddTable();
        t.Borders.Width = 0.5;
        t.LeftPadding = t.RightPadding = Unit.FromPoint(3);
        t.TopPadding = t.BottomPadding = Unit.FromPoint(1.5);
        foreach (var w in mm) t.AddColumn(Unit.FromMillimeter(w));
        var th = t.AddRow();
        th.HeadingFormat = true;
        th.Format.Font.Bold = true;
        th.Shading.Color = new Color(242, 242, 242);
        th.VerticalAlignment = VerticalAlignment.Center;
        for (var i = 0; i < heads.Length; i++) th.Cells[i].AddParagraph(heads[i]).Format.Alignment = ParagraphAlignment.Center;
        return t;
    }

    private static void FormPage(Document doc, Dossier d, Part p, IReadOnlyList<FormLine> lines, bool form)
    {
        var sec = PageHead(doc, d, p, false);
        var t = NewTable(sec, [126, 22, 38], ["Chỉ tiêu", "Mã chỉ tiêu", "Số tiền"]);
        foreach (var l in lines)
        {
            var r = t.AddRow();
            if (l.Bold) r.Format.Font.Bold = true;
            r.Cells[0].AddParagraph(l.Name).Format.LeftIndent = Unit.FromPoint(l.Level * 10);
            r.Cells[1].AddParagraph(Code(l, form)).Format.Alignment = ParagraphAlignment.Center;
            var value = l.Value is not decimal v ? "" : l.IsRate ? Infrastructure.Pdf.Money(v, 2) + "%" : Money(v);
            r.Cells[2].AddParagraph(value).Format.Alignment = ParagraphAlignment.Right;
        }
        PageFoot(sec, d, false);
    }

    private static void LossPage(Document doc, Dossier d)
    {
        var sec = PageHead(doc, d, LossPart, false);
        var t = NewTable(sec, [10, 20, 30, 32, 32, 34, 28], LossHeads);
        var no = t.AddRow();
        no.HeadingFormat = true;
        no.Format.Font.Italic = true;
        for (var i = 0; i < LossHeads.Length; i++) no.Cells[i].AddParagraph($"({i + 1})").Format.Alignment = ParagraphAlignment.Center;
        var stt = 0;
        void Row(string a, string b, decimal amount, decimal before, decimal now, decimal left, string last, bool bold)
        {
            var r = t.AddRow();
            if (bold) r.Format.Font.Bold = true;
            string[] cells = [a, b, Money(amount), Money(before), Money(now), Money(left), last];
            for (var i = 0; i < cells.Length; i++)
                r.Cells[i].AddParagraph(cells[i]).Format.Alignment = i is >= 2 and <= 5 ? ParagraphAlignment.Right : ParagraphAlignment.Center;
        }
        foreach (var l in d.Losses)
            Row((++stt).ToString(CultureInfo.InvariantCulture), l.LossYear.ToString(CultureInfo.InvariantCulture), l.Amount, l.UsedBefore, l.UsedThisYear,
                l.Remaining, l.LastYear.ToString(CultureInfo.InvariantCulture), false);
        Row("", "Tổng cộng", d.Losses.Sum(l => l.Amount), d.Losses.Sum(l => l.UsedBefore), d.Losses.Sum(l => l.UsedThisYear), d.Losses.Sum(l => l.Remaining), "", true);
        PageFoot(sec, d, false);
    }

    private static string Money(decimal v) => v == 0 ? "-" : v < 0 ? $"({Infrastructure.Pdf.Money(-v)})" : Infrastructure.Pdf.Money(v);
}
