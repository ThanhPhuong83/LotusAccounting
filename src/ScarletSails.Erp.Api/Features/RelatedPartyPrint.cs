using System.Globalization;
using ClosedXML.Excel;
using Dapper;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;
using static ScarletSails.Erp.Api.Domain.RelatedParty;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// In Phụ lục I "Thông tin về quan hệ liên kết và giao dịch liên kết" (kèm Nghị định 255/2026/NĐ-CP, kèm tờ khai quyết toán TNDN) — bản nháp để đối chiếu.
/// Mục IV chỉ in phần 1 (người nộp thuế ngành sản xuất, thương mại, dịch vụ).
/// </summary>
internal static class RelatedPartyPrint
{
    internal sealed record Data(string Company, string? TaxCode, string? Address, string? Phone, string? Email, string? Director, RptBuild Build);

    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");
    private const string Draft = "Bản nháp để đối chiếu — khai và nộp chính thức qua phần mềm hỗ trợ kê khai của cơ quan thuế.";
    private const string Pledge = "Tôi cam đoan số liệu khai trên là đúng và chịu trách nhiệm trước pháp luật về số liệu đã khai.";
    internal const string SheetName = "PL I GDLK";

    internal static async Task<Data> DataAsync(HttpContext ctx, Db db, RptBuild b)
    {
        await using var conn = await db.OpenAsync();
        var c = await conn.QuerySingleAsync<(string Name, string? TaxCode, string? Address, string? Phone, string? Email, string? Director)>(
            "select name, tax_code, address, phone, email, director from companies where id = @id", new { id = ctx.CompanyId() });
        return new Data(c.Name, c.TaxCode, c.Address, c.Phone, c.Email, c.Director, b);
    }

    private static string Money(decimal? v) => v is not decimal x ? "" : x == 0 ? "-" : x < 0 ? $"({Infrastructure.Pdf.Money(-x)})" : Infrastructure.Pdf.Money(x);
    private static string Rate(decimal? v) => v is not decimal x ? "" : Infrastructure.Pdf.Money(x, 2) + "%";

    /// <summary>Dòng Mục III theo thứ tự mẫu: (STT, nội dung, cấp, cột 3…13). Dòng tổng chỉ ghi các cột mẫu yêu cầu.</summary>
    internal sealed record Row3(string No, string Text, bool Bold, decimal? C3, decimal? C4, decimal? C5, string? C6, decimal? C7, decimal? C8, decimal? C9,
        string? C10, decimal? C11, decimal? C12, string? C13);

    internal static List<Row3> Section3(RptBuild b)
    {
        var rows = new List<Row3>();
        var cells = b.Cells;
        decimal? Sum(IEnumerable<RptCell> cs, Func<RptCell, decimal?> f) => cs.Select(f).Where(v => v is not null).Select(v => v!.Value).DefaultIfEmpty().Sum() is var s
            && cs.Any(c => f(c) is not null) ? s : null;
        Row3 Total(string no, string text, IEnumerable<RptCell> cs, bool bold) => new(no, text, bold, cs.Sum(c => c.Sale), Sum(cs, c => c.SaleArm), null, null,
            cs.Sum(c => c.Purchase), Sum(cs, c => c.PurchaseArm), null, null, null, null, null);
        rows.Add(new Row3("I", "Tổng giá trị giao dịch phát sinh từ hoạt động kinh doanh", true, b.TotalRevenue, null, null, null, b.TotalCost, null, null, null, null, null, null));
        rows.Add(Total("II", "Tổng giá trị giao dịch phát sinh từ hoạt động liên kết", cells, true));
        void Leaf(string code)
        {
            var cs = cells.Where(c => c.Category == code).ToList();
            rows.Add(Total(code, CategoryName(code), cs, false));
            var letter = 0;
            foreach (var c in cs)
                rows.Add(new Row3(code.StartsWith("2.4") ? ((char)('A' + letter++)).ToString() : ((char)('a' + letter++)).ToString(), c.PartyName, false,
                    c.Sale, c.SaleArm, c.SaleDiff, c.SaleMethod, c.Purchase, c.PurchaseArm, c.PurchaseDiff, c.PurchaseMethod, c.Profit, c.Collection, c.Apa ? "x" : null));
        }
        rows.Add(Total("1", "Hàng hóa", cells.Where(c => c.Category.StartsWith('1')), true));
        Leaf("1.1");
        Leaf("1.2");
        rows.Add(Total("2", "Dịch vụ", cells.Where(c => c.Category.StartsWith('2')), true));
        Leaf("2.1");
        Leaf("2.2");
        Leaf("2.3");
        rows.Add(Total("2.4", "Hoạt động tài chính", cells.Where(c => c.Category.StartsWith("2.4")), false));
        Leaf("2.4.1");
        Leaf("2.4.2");
        Leaf("2.5");
        return rows;
    }

    private static readonly string[] Heads3 =
    [
        "STT", "Nội dung", "Bán ra: giá trị ghi nhận của GDLK", "Bán ra: giá trị xác định lại theo giá GD độc lập", "Chênh lệch (5)=(4)-(3)",
        "Phương pháp xác định giá", "Mua vào: giá trị ghi nhận của GDLK", "Mua vào: giá trị xác định lại theo giá GD độc lập", "Chênh lệch (9)=(8)-(7)",
        "Phương pháp xác định giá", "Lợi nhuận tăng do xác định lại theo giá GD độc lập (11)=(5)+(9)", "Thu hộ, chi hộ, phân bổ cơ sở thường trú",
        "Giao dịch thuộc phạm vi áp dụng APA",
    ];

    private static readonly string[] Heads4 = ["STT", "Chỉ tiêu", "Giá trị GDLK xác định theo Hồ sơ", "Giá trị GDLK xác định giá theo APA",
        "Giá trị giao dịch với các bên độc lập", "Tổng giá trị phát sinh từ hoạt động kinh doanh trong kỳ (6)=(3)+(4)+(5)"];

    private static IEnumerable<(string Code, string Text, bool Met, bool Ticked)> Section2(RptBuild b)
    {
        var d = b.Declaration;
        bool Met(string k) => b.Exemptions.First(e => e.Key == k).Met;
        yield return ("1", "Miễn kê khai xác định giá giao dịch liên kết tại mục III, mục IV và được miễn lập Hồ sơ xác định giá giao dịch liên kết — người nộp thuế chỉ phát sinh giao dịch với các bên liên kết là đối tượng nộp thuế thu nhập doanh nghiệp tại Việt Nam, áp dụng cùng mức thuế suất thuế thu nhập doanh nghiệp với người nộp thuế và không bên nào được hưởng ưu đãi thuế thu nhập doanh nghiệp trong kỳ tính thuế", Met("ex1"), d.Ex1);
        yield return ("2", "Miễn lập Hồ sơ xác định giá giao dịch liên kết", false, false);
        yield return ("a", "Người nộp thuế có phát sinh giao dịch liên kết nhưng tổng doanh thu phát sinh của kỳ tính thuế dưới 50 tỷ đồng và tổng giá trị tất cả các giao dịch liên kết phát sinh trong kỳ tính thuế dưới 30 tỷ đồng", Met("ex2a"), d.Ex2a);
        yield return ("b", "Người nộp thuế đã ký kết Thỏa thuận trước về phương pháp xác định giá tính thuế thực hiện nộp Báo cáo thường niên theo quy định pháp luật về Thỏa thuận trước về phương pháp xác định giá tính thuế", Met("ex2b"), d.Ex2b);
        yield return ("c", "Người nộp thuế thực hiện kinh doanh không phát sinh doanh thu, chi phí từ hoạt động khai thác, sử dụng tài sản vô hình, có doanh thu dưới 500 tỷ đồng, áp dụng tỷ suất lợi nhuận thuần chưa trừ chi phí lãi vay và thuế thu nhập doanh nghiệp (không bao gồm chênh lệch doanh thu và chi phí của hoạt động tài chính) trên doanh thu thuần: Phân phối từ 5% trở lên; Sản xuất từ 10% trở lên; Gia công từ 15% trở lên", Met("ex2c"), d.Ex2c);
    }

    private static List<RptPartyRow> Section1Parties(RptBuild b) => b.Parties.Where(p => b.PartiesWithTx.Contains(p.Id)).OrderBy(p => p.Code).ToList();

    private static string[] Info(Data d) =>
    [
        $"[01] Tên người nộp thuế: {d.Company}",
        $"[02] Mã số thuế: {d.TaxCode}",
        $"[03] Địa chỉ: {d.Address}",
        "[04] Xã/phường/đặc khu: ……………    [05] Tỉnh/thành phố: ……………",
        $"[06] Điện thoại: {d.Phone}    [07] Email: {d.Email}",
        "[08] Tên đại lý thuế (nếu có): ……………    [09] Mã số thuế: ……………",
    ];

    // ================================================================ Excel

    public static byte[] Excel(Data d)
    {
        using var wb = new XLWorkbook();
        AddSheet(wb, d);
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    internal static void AddSheet(XLWorkbook wb, Data d)
    {
        var b = d.Build;
        var ws = wb.Worksheets.Add(SheetName);
        ws.Style.Font.FontName = "Times New Roman";
        ws.Style.Font.FontSize = 10;
        const int cols = 15; // STT, nội dung + 12 cột số / cột A–M của Mục I
        double[] widths = [6, 40, 14, 14, 14, 9, 14, 14, 14, 9, 14, 12, 8, 6, 6];
        for (var c = 0; c < widths.Length; c++) ws.Column(c + 1).Width = widths[c];
        var row = 1;
        void Center(string text, bool bold = false, bool italic = false, double size = 10)
        {
            var cell = ws.Range(row, 1, row, cols).Merge().FirstCell();
            cell.SetValue(text).Style.Font.SetBold(bold).Font.SetItalic(italic).Font.SetFontSize(size).Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center)
                .Alignment.SetWrapText();
            row++;
        }
        Center("PHỤ LỤC I", true);
        Center($"(Kèm theo {Decree} ngày 30 tháng 6 năm 2026 của Chính phủ)", italic: true);
        Center("THÔNG TIN VỀ QUAN HỆ LIÊN KẾT VÀ GIAO DỊCH LIÊN KẾT", true, size: 12);
        Center("(Kèm theo Tờ khai quyết toán thuế thu nhập doanh nghiệp)", italic: true);
        Center($"Kỳ tính thuế: Từ 01/01/{b.Year} đến 31/12/{b.Year}", true);
        ws.Range(row, 1, row, cols).Merge().FirstCell().SetValue(Draft).Style.Font.SetItalic().Font.SetFontColor(XLColor.FromHtml("#B42318"))
            .Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
        row += 2;
        foreach (var line in Info(d))
        {
            ws.Range(row, 1, row, cols).Merge().FirstCell().SetValue(line);
            row++;
        }
        row++;

        // Mục I
        ws.Cell(row++, 1).SetValue("MỤC I. THÔNG TIN VỀ CÁC BÊN LIÊN KẾT").Style.Font.SetBold();
        var top = row;
        string[] h1 = ["STT", "Tên bên liên kết", "Quốc gia", "Mã số thuế"];
        for (var c = 0; c < h1.Length; c++) ws.Cell(row, c + 1).SetValue(h1[c]);
        ws.Range(row, 5, row, 5 + Forms.Length - 1).Merge().FirstCell().SetValue("Hình thức quan hệ liên kết (5)");
        row++;
        for (var c = 0; c < 4; c++) ws.Cell(row, c + 1).SetValue($"({c + 1})");
        for (var k = 0; k < Forms.Length; k++) ws.Cell(row, 5 + k).SetValue(Forms[k].Letter.ToUpper(Vi));
        ws.Range(top, 1, row, 4 + Forms.Length).Style.Font.SetBold().Fill.SetBackgroundColor(XLColor.FromHtml("#F2F2F2"))
            .Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center).Alignment.SetWrapText();
        row++;
        var stt = 0;
        foreach (var p in Section1Parties(b))
        {
            ws.Cell(row, 1).SetValue(++stt);
            ws.Cell(row, 2).SetValue(p.Name);
            ws.Cell(row, 3).SetValue(p.Country);
            ws.Cell(row, 4).SetValue(p.TaxCode ?? p.NoTaxCodeReason ?? "");
            for (var k = 0; k < Forms.Length; k++)
                if (p.Forms.Contains(Forms[k].Letter)) ws.Cell(row, 5 + k).SetValue("x").Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
            row++;
        }
        ws.Range(top, 1, row - 1, 4 + Forms.Length).Style.Border.SetOutsideBorder(XLBorderStyleValues.Thin).Border.SetInsideBorder(XLBorderStyleValues.Thin);
        row++;

        // Mục II
        ws.Range(row, 1, row, cols).Merge().FirstCell().SetValue("MỤC II. CÁC TRƯỜNG HỢP ĐƯỢC MIỄN KÊ KHAI, MIỄN LẬP HỒ SƠ XÁC ĐỊNH GIÁ GIAO DỊCH LIÊN KẾT").Style.Font.SetBold();
        row++;
        top = row;
        ws.Cell(row, 1).SetValue("STT");
        ws.Range(row, 2, row, 12).Merge().FirstCell().SetValue("Trường hợp miễn trừ");
        ws.Range(row, 13, row, 14).Merge().FirstCell().SetValue("Thuộc diện miễn trừ");
        ws.Range(row, 1, row, 14).Style.Font.SetBold().Fill.SetBackgroundColor(XLColor.FromHtml("#F2F2F2")).Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
        row++;
        foreach (var e in Section2(b))
        {
            ws.Cell(row, 1).SetValue(e.Code).Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
            ws.Range(row, 2, row, 12).Merge().FirstCell().SetValue(e.Text).Style.Alignment.SetWrapText();
            ws.Row(row).Height = e.Text.Length > 150 ? 54 : e.Text.Length > 60 ? 28 : 15;
            ws.Range(row, 13, row, 14).Merge().FirstCell().SetValue(e.Ticked ? "x" : "").Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
            if (e.Code == "2") ws.Range(row, 1, row, 14).Style.Font.SetBold();
            row++;
        }
        ws.Range(top, 1, row - 1, 14).Style.Border.SetOutsideBorder(XLBorderStyleValues.Thin).Border.SetInsideBorder(XLBorderStyleValues.Thin);
        row++;

        if (b.Declaration.Ex1)
        {
            ws.Range(row, 1, row, cols).Merge().FirstCell().SetValue("Thuộc trường hợp khoản 1 Điều 20 — không kê khai Mục III và Mục IV.").Style.Font.SetItalic();
            row += 2;
        }
        else
        {
            // Mục III
            ws.Cell(row++, 1).SetValue("MỤC III. THÔNG TIN XÁC ĐỊNH GIÁ GIAO DỊCH LIÊN KẾT").Style.Font.SetBold();
            top = row;
            for (var c = 0; c < Heads3.Length; c++) ws.Cell(row, c + 1).SetValue(Heads3[c]);
            ws.Row(row).Height = 64;
            row++;
            string[] nums = ["(1)", "(2)", "(3)", "(4)", "(5)=(4)-(3)", "(6)", "(7)", "(8)", "(9)=(8)-(7)", "(10)", "(11)=(5)+(9)", "(12)", "(13)"];
            for (var c = 0; c < nums.Length; c++) ws.Cell(row, c + 1).SetValue(nums[c]);
            ws.Range(top, 1, row, Heads3.Length).Style.Font.SetBold().Fill.SetBackgroundColor(XLColor.FromHtml("#F2F2F2"))
                .Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center).Alignment.SetVertical(XLAlignmentVerticalValues.Center).Alignment.SetWrapText();
            row++;
            foreach (var r in Section3(b))
            {
                ws.Cell(row, 1).SetValue(r.No).Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
                ws.Cell(row, 2).SetValue(r.Text).Style.Alignment.SetWrapText();
                void N(int col, decimal? v) { if (v is decimal x) ws.Cell(row, col).SetValue(x); }
                N(3, r.C3); N(4, r.C4); N(5, r.C5); N(7, r.C7); N(8, r.C8); N(9, r.C9); N(11, r.C11); N(12, r.C12);
                ws.Cell(row, 6).SetValue(r.C6 ?? "");
                ws.Cell(row, 10).SetValue(r.C10 ?? "");
                ws.Cell(row, 13).SetValue(r.C13 ?? "");
                if (r.Bold) ws.Range(row, 1, row, Heads3.Length).Style.Font.SetBold();
                row++;
            }
            ws.Range(top + 2, 3, row - 1, 12).Style.NumberFormat.Format = "#,##0;(#,##0);\"-\"";
            ws.Range(top + 2, 6, row - 1, 6).Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
            ws.Range(top + 2, 10, row - 1, 10).Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
            ws.Range(top + 2, 13, row - 1, 13).Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
            ws.Range(top, 1, row - 1, Heads3.Length).Style.Border.SetOutsideBorder(XLBorderStyleValues.Thin).Border.SetInsideBorder(XLBorderStyleValues.Thin);
            row++;

            // Mục IV phần 1
            ws.Range(row, 1, row, cols).Merge().FirstCell().SetValue("MỤC IV. KẾT QUẢ SẢN XUẤT KINH DOANH SAU KHI XÁC ĐỊNH GIÁ GIAO DỊCH LIÊN KẾT").Style.Font.SetBold();
            row++;
            ws.Range(row, 1, row, cols).Merge().FirstCell().SetValue("1. Dành cho người nộp thuế thuộc các ngành sản xuất, thương mại, dịch vụ").Style.Font.SetBold();
            row++;
            ws.Range(row, 1, row, cols).Merge().FirstCell()
                .SetValue($"Người nộp thuế đã ký thỏa thuận trước về phương pháp xác định giá tính thuế (APA):   Có {(b.Declaration.Apa ? "☒" : "☐")}   Không {(b.Declaration.Apa ? "☐" : "☒")}");
            row++;
            top = row;
            ws.Cell(row, 1).SetValue(Heads4[0]);
            ws.Range(row, 2, row, 6).Merge().FirstCell().SetValue(Heads4[1]);
            ws.Range(row, 7, row, 8).Merge().FirstCell().SetValue(Heads4[2]);
            ws.Cell(row, 9).SetValue(Heads4[3]);
            ws.Range(row, 10, row, 11).Merge().FirstCell().SetValue(Heads4[4]);
            ws.Range(row, 12, row, 14).Merge().FirstCell().SetValue(Heads4[5]);
            ws.Row(row).Height = 44;
            row++;
            ws.Cell(row, 1).SetValue("(1)");
            ws.Range(row, 2, row, 6).Merge().FirstCell().SetValue("(2)");
            ws.Range(row, 7, row, 8).Merge().FirstCell().SetValue("(3)");
            ws.Cell(row, 9).SetValue("(4)");
            ws.Range(row, 10, row, 11).Merge().FirstCell().SetValue("(5)");
            ws.Range(row, 12, row, 14).Merge().FirstCell().SetValue("(6)=(3)+(4)+(5)");
            ws.Range(top, 1, row, 14).Style.Font.SetBold().Fill.SetBackgroundColor(XLColor.FromHtml("#F2F2F2"))
                .Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center).Alignment.SetVertical(XLAlignmentVerticalValues.Center).Alignment.SetWrapText();
            row++;
            foreach (var r in b.Profit)
            {
                ws.Cell(row, 1).SetValue(r.Code == "1x" ? "" : r.Code).Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
                ws.Range(row, 2, row, 6).Merge().FirstCell().SetValue(r.Name).Style.Alignment.SetWrapText();
                if (r.Name.Length > 90) ws.Row(row).Height = r.Name.Length > 200 ? 54 : 28;
                var fmt = r.IsRate ? "0.00\"%\"" : "#,##0;(#,##0);\"-\"";
                void N(int c1, int c2, decimal? v)
                {
                    var cell = ws.Range(row, c1, row, c2).Merge().FirstCell();
                    if (v is decimal x) { cell.SetValue(x); cell.Style.NumberFormat.Format = fmt; }
                }
                N(7, 8, r.C3); N(9, 9, r.C4); N(10, 11, r.C5); N(12, 14, r.C6);
                if (r.Bold) ws.Range(row, 1, row, 14).Style.Font.SetBold();
                row++;
            }
            ws.Range(top, 1, row - 1, 14).Style.Border.SetOutsideBorder(XLBorderStyleValues.Thin).Border.SetInsideBorder(XLBorderStyleValues.Thin);
            row++;
        }

        ws.Range(row, 1, row, cols).Merge().FirstCell().SetValue(Pledge).Style.Font.SetItalic();
        row += 2;
        ws.Range(row, 1, row, 5).Merge().FirstCell().SetValue("NHÂN VIÊN ĐẠI LÝ THUẾ").Style.Font.SetBold().Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
        ws.Range(row, 9, row, 15).Merge().FirstCell().SetValue($"......, ngày ..... tháng ..... năm {b.Year + 1}").Style.Font.SetItalic()
            .Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
        row++;
        ws.Range(row, 1, row, 5).Merge().FirstCell().SetValue("Họ và tên: ……………  Chứng chỉ hành nghề số: ……………").Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
        ws.Range(row, 9, row, 15).Merge().FirstCell().SetValue("NGƯỜI NỘP THUẾ hoặc ĐẠI DIỆN HỢP PHÁP CỦA NGƯỜI NỘP THUẾ").Style.Font.SetBold()
            .Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center).Alignment.SetWrapText();
        row++;
        ws.Range(row, 9, row, 15).Merge().FirstCell().SetValue("(Ký, ghi rõ họ tên; chức vụ và đóng dấu (nếu có))").Style.Font.SetItalic()
            .Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
        if (!string.IsNullOrWhiteSpace(d.Director))
            ws.Range(row + 5, 9, row + 5, 15).Merge().FirstCell().SetValue(d.Director).Style.Font.SetBold().Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
        ws.PageSetup.PaperSize = XLPaperSize.A4Paper;
        ws.PageSetup.PageOrientation = XLPageOrientation.Landscape;
        ws.PageSetup.FitToPages(1, 0);
    }

    // ================================================================ PDF

    public static byte[] Pdf(Data d)
    {
        var doc = Infrastructure.Pdf.NewDocument($"Phụ lục I giao dịch liên kết năm {d.Build.Year}");
        doc.Styles[StyleNames.Normal]!.Font.Size = 8;
        AddPages(doc, d);
        return Infrastructure.Pdf.Render(doc, pdf => Infrastructure.Pdf.Watermark(pdf, "BẢN NHÁP"));
    }

    private static Paragraph P(Section sec, string text, bool bold = false, bool italic = false, ParagraphAlignment align = ParagraphAlignment.Left, double size = 0)
    {
        var p = sec.AddParagraph(text);
        p.Format.Font.Bold = bold;
        p.Format.Font.Italic = italic;
        p.Format.Alignment = align;
        if (size > 0) p.Format.Font.Size = size;
        return p;
    }

    private static Table NewTable(Section sec, double[] mm)
    {
        var t = sec.AddTable();
        t.Borders.Width = 0.5;
        t.LeftPadding = t.RightPadding = Unit.FromPoint(2);
        t.TopPadding = t.BottomPadding = Unit.FromPoint(1);
        foreach (var w in mm) t.AddColumn(Unit.FromMillimeter(w));
        return t;
    }

    private static Row Head(Table t, IReadOnlyList<string> cells)
    {
        var r = t.AddRow();
        r.HeadingFormat = true;
        r.Format.Font.Bold = true;
        r.Shading.Color = new Color(242, 242, 242);
        r.VerticalAlignment = VerticalAlignment.Center;
        for (var i = 0; i < cells.Count; i++) r.Cells[i].AddParagraph(cells[i]).Format.Alignment = ParagraphAlignment.Center;
        return r;
    }

    internal static void AddPages(Document doc, Data d)
    {
        var b = d.Build;
        var sec = Infrastructure.Pdf.AddPage(doc, true);
        sec.PageSetup.StartingNumber = 1;
        var foot = sec.Footers.Primary.AddParagraph();
        foot.Format.Font.Size = 7;
        foot.Format.Alignment = ParagraphAlignment.Right;
        foot.AddText("Phụ lục I (NĐ 255/2026) — trang ");
        foot.AddPageField();
        foot.AddText("/");
        foot.AddSectionPagesField();
        P(sec, "PHỤ LỤC I", true, align: ParagraphAlignment.Center, size: 11);
        P(sec, $"(Kèm theo {Decree} ngày 30 tháng 6 năm 2026 của Chính phủ)", italic: true, align: ParagraphAlignment.Center);
        P(sec, "THÔNG TIN VỀ QUAN HỆ LIÊN KẾT VÀ GIAO DỊCH LIÊN KẾT", true, align: ParagraphAlignment.Center, size: 12);
        P(sec, "(Kèm theo Tờ khai quyết toán thuế thu nhập doanh nghiệp)", italic: true, align: ParagraphAlignment.Center);
        P(sec, $"Kỳ tính thuế: Từ 01/01/{b.Year} đến 31/12/{b.Year}", true, align: ParagraphAlignment.Center);
        var draft = P(sec, Draft, italic: true, align: ParagraphAlignment.Center, size: 7);
        draft.Format.Font.Color = new Color(180, 35, 24);
        draft.Format.SpaceAfter = Unit.FromPoint(4);
        foreach (var line in Info(d)) P(sec, line);

        P(sec, "MỤC I. THÔNG TIN VỀ CÁC BÊN LIÊN KẾT", true).Format.SpaceBefore = Unit.FromPoint(6);
        var t1 = NewTable(sec, [10, 75, 30, 40, .. Enumerable.Repeat(9.8, Forms.Length)]);
        Head(t1, ["STT", "Tên bên liên kết", "Quốc gia", "Mã số thuế", .. Forms.Select(f => f.Letter.ToUpper(Vi))]);
        var stt = 0;
        foreach (var p in Section1Parties(b))
        {
            var r = t1.AddRow();
            r.Cells[0].AddParagraph((++stt).ToString(CultureInfo.InvariantCulture)).Format.Alignment = ParagraphAlignment.Center;
            r.Cells[1].AddParagraph(p.Name);
            r.Cells[2].AddParagraph(p.Country);
            r.Cells[3].AddParagraph(p.TaxCode ?? p.NoTaxCodeReason ?? "");
            for (var k = 0; k < Forms.Length; k++)
                r.Cells[4 + k].AddParagraph(p.Forms.Contains(Forms[k].Letter) ? "x" : "").Format.Alignment = ParagraphAlignment.Center;
        }

        P(sec, "MỤC II. CÁC TRƯỜNG HỢP ĐƯỢC MIỄN KÊ KHAI, MIỄN LẬP HỒ SƠ XÁC ĐỊNH GIÁ GIAO DỊCH LIÊN KẾT", true).Format.SpaceBefore = Unit.FromPoint(6);
        var t2 = NewTable(sec, [12, 225, 36]);
        Head(t2, ["STT", "Trường hợp miễn trừ", "Thuộc diện miễn trừ"]);
        foreach (var e in Section2(b))
        {
            var r = t2.AddRow();
            if (e.Code == "2") r.Format.Font.Bold = true;
            r.Cells[0].AddParagraph(e.Code).Format.Alignment = ParagraphAlignment.Center;
            r.Cells[1].AddParagraph(e.Text);
            r.Cells[2].AddParagraph(e.Ticked ? "x" : "").Format.Alignment = ParagraphAlignment.Center;
        }

        if (b.Declaration.Ex1)
            P(sec, "Thuộc trường hợp khoản 1 Điều 20 — không kê khai Mục III và Mục IV.", italic: true).Format.SpaceBefore = Unit.FromPoint(6);
        else
        {
            P(sec, "MỤC III. THÔNG TIN XÁC ĐỊNH GIÁ GIAO DỊCH LIÊN KẾT", true).Format.SpaceBefore = Unit.FromPoint(6);
            P(sec, "Đơn vị tiền: Đồng Việt Nam", italic: true, align: ParagraphAlignment.Right);
            var t3 = NewTable(sec, [10, 48, 21, 21, 19, 14, 21, 21, 19, 14, 22, 21, 12]);
            Head(t3, Heads3);
            Head(t3, ["(1)", "(2)", "(3)", "(4)", "(5)=(4)-(3)", "(6)", "(7)", "(8)", "(9)=(8)-(7)", "(10)", "(11)=(5)+(9)", "(12)", "(13)"]).Format.Font.Italic = true;
            foreach (var x in Section3(b))
            {
                var r = t3.AddRow();
                if (x.Bold) r.Format.Font.Bold = true;
                string[] cells = [x.No, x.Text, Money(x.C3), Money(x.C4), Money(x.C5), x.C6 ?? "", Money(x.C7), Money(x.C8), Money(x.C9), x.C10 ?? "",
                    Money(x.C11), Money(x.C12), x.C13 ?? ""];
                for (var i = 0; i < cells.Length; i++)
                    r.Cells[i].AddParagraph(cells[i]).Format.Alignment = i is 0 or 5 or 9 or 12 ? ParagraphAlignment.Center : i == 1 ? ParagraphAlignment.Left : ParagraphAlignment.Right;
            }

            P(sec, "MỤC IV. KẾT QUẢ SẢN XUẤT KINH DOANH SAU KHI XÁC ĐỊNH GIÁ GIAO DỊCH LIÊN KẾT", true).Format.SpaceBefore = Unit.FromPoint(6);
            P(sec, "1. Dành cho người nộp thuế thuộc các ngành sản xuất, thương mại, dịch vụ", true);
            P(sec, $"Người nộp thuế đã ký thỏa thuận trước về phương pháp xác định giá tính thuế (APA):   Có {(b.Declaration.Apa ? "[x]" : "[ ]")}   Không {(b.Declaration.Apa ? "[ ]" : "[x]")}");
            var t4 = NewTable(sec, [12, 145, 29, 29, 29, 29]);
            Head(t4, Heads4);
            Head(t4, ["(1)", "(2)", "(3)", "(4)", "(5)", "(6)=(3)+(4)+(5)"]).Format.Font.Italic = true;
            foreach (var x in b.Profit)
            {
                var r = t4.AddRow();
                if (x.Bold) r.Format.Font.Bold = true;
                string F(decimal? v) => x.IsRate ? Rate(v) : Money(v);
                string[] cells = [x.Code == "1x" ? "" : x.Code, x.Name, F(x.C3), F(x.C4), F(x.C5), F(x.C6)];
                for (var i = 0; i < cells.Length; i++)
                    r.Cells[i].AddParagraph(cells[i]).Format.Alignment = i == 0 ? ParagraphAlignment.Center : i == 1 ? ParagraphAlignment.Left : ParagraphAlignment.Right;
            }
        }

        P(sec, Pledge, italic: true).Format.SpaceBefore = Unit.FromPoint(8);
        var sign = sec.AddTable();
        sign.AddColumn(Unit.FromMillimeter(120));
        sign.AddColumn(Unit.FromMillimeter(153));
        string[][] texts =
        [
            ["NHÂN VIÊN ĐẠI LÝ THUẾ", $"......, ngày ..... tháng ..... năm {b.Year + 1}"],
            ["Họ và tên: ……………", "NGƯỜI NỘP THUẾ hoặc ĐẠI DIỆN HỢP PHÁP CỦA NGƯỜI NỘP THUẾ"],
            ["Chứng chỉ hành nghề số: ……………", "(Ký, ghi rõ họ tên; chức vụ và đóng dấu (nếu có))"],
            ["", d.Director ?? ""],
        ];
        for (var i = 0; i < texts.Length; i++)
        {
            var r = sign.AddRow();
            if (i == 0) r.TopPadding = Unit.FromPoint(8);
            if (i == 3) r.TopPadding = Unit.FromPoint(40);
            for (var c = 0; c < 2; c++)
            {
                var p = r.Cells[c].AddParagraph(texts[i][c]);
                p.Format.Alignment = ParagraphAlignment.Center;
                p.Format.Font.Bold = (c == 0 && i == 0) || (c == 1 && i is 1 or 3);
                p.Format.Font.Italic = c == 1 && i is 0 or 2;
            }
        }
    }
}
