using System.Globalization;
using ClosedXML.Excel;
using Dapper;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;

namespace ScarletSails.Erp.Api.Features;

/// <summary>Biên bản đối chiếu số dư phải thu / phải trả nội bộ giữa hai đơn vị (167): số dư từng TK hai bên, chênh lệch, chứng từ chưa đối ứng, xác nhận.</summary>
internal static class IntraPrint
{
    internal sealed record Party(string Code, string Name, string? TaxCode, string? Address, string? Director, string? ChiefAccountant);

    internal sealed record Data(Party A, Party B, IntraService.Relation Relation, IntraEndpoints.ReconRow Row, IntraService.ReconData Live, bool Changed);

    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");

    internal static async Task<Data> DataAsync(System.Data.IDbConnection conn, IntraService.Relation r, IntraEndpoints.ReconRow x)
    {
        async Task<Party> P(int id) => await conn.QuerySingleAsync<Party>(
            "select code as \"Code\", name as \"Name\", tax_code as \"TaxCode\", address as \"Address\", director as \"Director\", chief_accountant as \"ChiefAccountant\" from companies where id = @id",
            new { id });
        var live = await IntraService.ReconAsync(conn, r, x.From, x.AsOf, x.Id);
        return new Data(await P(r.CompanyAId), await P(r.CompanyBId), r, x, live, !IntraService.SameBalances(live, x.Detail));
    }

    private static string M(decimal v) => v == 0 ? "-" : v < 0 ? $"({Infrastructure.Pdf.Money(-v)})" : Infrastructure.Pdf.Money(v);

    private static string Title(Data d) => d.Relation.Kind == "branch"
        ? "BIÊN BẢN ĐỐI CHIẾU PHẢI THU, PHẢI TRẢ NỘI BỘ"
        : "BIÊN BẢN ĐỐI CHIẾU CÔNG NỢ GIỮA CÁC ĐƠN VỊ TRONG TẬP ĐOÀN";

    private static IEnumerable<string> Head(Data d)
    {
        yield return $"Ngày đối chiếu: {d.Row.AsOf:dd'/'MM'/'yyyy} (phát sinh từ {d.Row.From:dd'/'MM'/'yyyy})";
        foreach (var (label, p) in new[] { ("Bên A", d.A), ("Bên B", d.B) })
            yield return $"{label}: {p.Name}" + (p.TaxCode is null ? "" : $" — MST {p.TaxCode}") + (p.Address is null ? "" : $" — {p.Address}");
        yield return d.Relation.Kind == "branch" ? "Quan hệ: bên A là đơn vị cấp trên, bên B là đơn vị trực thuộc hạch toán phụ thuộc." : "Quan hệ: công ty cùng tập đoàn.";
    }

    private static IEnumerable<string> Tail(Data d)
    {
        var x = d.Row;
        yield return $"Số dư bên A (Nợ − Có): {M(x.ABalance)}; số dư bên B (Nợ − Có): {M(x.BBalance)}; chênh lệch (A + B): {M(x.Diff)}"
                     + (x.Diff == 0 ? " — khớp." : " — chưa khớp.");
        if (d.Changed) yield return "Lưu ý: số dư trong sổ đã thay đổi sau khi lập biên bản — biên bản này không còn khớp sổ hiện tại.";
        yield return $"Bên A xác nhận: {(x.AConfirmedAt is { } a ? $"{x.AConfirmedByName} ngày {a:dd'/'MM'/'yyyy HH':'mm}" : "chưa xác nhận")}" + (x.ANote is null ? "" : $" — ý kiến: {x.ANote}");
        yield return $"Bên B xác nhận: {(x.BConfirmedAt is { } b ? $"{x.BConfirmedByName} ngày {b:dd'/'MM'/'yyyy HH':'mm}" : "chưa xác nhận")}" + (x.BNote is null ? "" : $" — ý kiến: {x.BNote}");
    }

    public static byte[] Excel(Data d)
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("Doi chieu noi bo");
        ws.Style.Font.FontName = "Times New Roman";
        ws.Style.Font.FontSize = 11;
        double[] widths = [14, 40, 16, 16, 16, 16];
        for (var c = 0; c < widths.Length; c++) ws.Column(c + 1).Width = widths[c];
        var row = 1;
        void Line(string text, bool bold = false, bool center = false)
        {
            var cell = ws.Range(row, 1, row, 6).Merge().FirstCell();
            cell.SetValue(text).Style.Font.SetBold(bold).Alignment.SetWrapText();
            if (center) cell.Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
            row++;
        }
        Line(Title(d), true, true);
        foreach (var h in Head(d)) Line(h);
        row++;
        foreach (var (label, p, rows) in new[] { ("Sổ bên A", d.A, d.Live.A), ("Sổ bên B", d.B, d.Live.B) })
        {
            Line($"{label} — {p.Name}", true);
            string[] h = ["TK", "Tên TK", "Số dư đầu kỳ", "Phát sinh Nợ", "Phát sinh Có", "Số dư cuối (Nợ − Có)"];
            for (var c = 0; c < h.Length; c++) ws.Cell(row, c + 1).SetValue(h[c]).Style.Font.SetBold().Fill.SetBackgroundColor(XLColor.FromHtml("#F2F2F2"));
            row++;
            foreach (var b in rows)
            {
                ws.Cell(row, 1).SetValue(b.Account);
                ws.Cell(row, 2).SetValue(b.Name ?? "");
                ws.Cell(row, 3).SetValue(b.Opening);
                ws.Cell(row, 4).SetValue(b.Debit);
                ws.Cell(row, 5).SetValue(b.Credit);
                ws.Cell(row, 6).SetValue(b.Balance);
                row++;
            }
            ws.Cell(row, 2).SetValue("Cộng").Style.Font.SetBold();
            ws.Cell(row, 6).SetValue(rows.Sum(b => b.Balance)).Style.Font.SetBold();
            row += 2;
        }
        ws.Range(1, 3, row, 6).Style.NumberFormat.Format = "#,##0;(#,##0);-";
        if (d.Live.Items.Count > 0)
        {
            Line("Chứng từ nội bộ chưa đối ứng / chưa ghi sổ bên kia", true);
            string[] h = ["Ngày", "Đơn vị · chứng từ", "Số tiền", "Tình trạng", "Phiếu đối ứng", "Ghi chú"];
            for (var c = 0; c < h.Length; c++) ws.Cell(row, c + 1).SetValue(h[c]).Style.Font.SetBold().Fill.SetBackgroundColor(XLColor.FromHtml("#F2F2F2"));
            row++;
            foreach (var i in d.Live.Items)
            {
                ws.Cell(row, 1).SetValue(i.Date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture));
                ws.Cell(row, 2).SetValue($"{i.CompanyCode} · {i.VoucherNo}");
                ws.Cell(row, 3).SetValue(i.Amount).Style.NumberFormat.Format = "#,##0";
                ws.Cell(row, 4).SetValue(i.StateName);
                ws.Cell(row, 5).SetValue(i.TargetNo ?? "");
                ws.Cell(row, 6).SetValue(i.Message ?? "");
                row++;
            }
            row++;
        }
        foreach (var t in Tail(d)) Line(t);
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    public static byte[] Pdf(Data d)
    {
        var doc = Infrastructure.Pdf.NewDocument(Title(d));
        doc.Styles[StyleNames.Normal]!.Font.Size = 9;
        var sec = Infrastructure.Pdf.AddPage(doc, false);
        Paragraph P(string text, bool bold = false, ParagraphAlignment align = ParagraphAlignment.Left, double size = 0)
        {
            var p = sec.AddParagraph(text);
            p.Format.Font.Bold = bold;
            p.Format.Alignment = align;
            if (size > 0) p.Format.Font.Size = size;
            p.Format.SpaceAfter = Unit.FromPoint(2);
            return p;
        }
        P(Title(d), true, ParagraphAlignment.Center, 12);
        foreach (var h in Head(d)) P(h);
        Table NewTable(double[] mm, string[] head)
        {
            var t = sec.AddTable();
            t.Borders.Width = 0.5;
            t.LeftPadding = t.RightPadding = Unit.FromPoint(2);
            foreach (var w in mm) t.AddColumn(Unit.FromMillimeter(w));
            var r = t.AddRow();
            r.HeadingFormat = true;
            r.Format.Font.Bold = true;
            r.Shading.Color = new Color(242, 242, 242);
            for (var i = 0; i < head.Length; i++) r.Cells[i].AddParagraph(head[i]).Format.Alignment = ParagraphAlignment.Center;
            return t;
        }
        void Num(Row r, int c, decimal v) => r.Cells[c].AddParagraph(M(v)).Format.Alignment = ParagraphAlignment.Right;
        foreach (var (label, p, rows) in new[] { ("Sổ bên A", d.A, d.Live.A), ("Sổ bên B", d.B, d.Live.B) })
        {
            P($"{label} — {p.Name}", true).Format.SpaceBefore = Unit.FromPoint(6);
            var t = NewTable([16, 58, 26, 26, 26, 28], ["TK", "Tên TK", "Số dư đầu kỳ", "Phát sinh Nợ", "Phát sinh Có", "Số dư cuối (Nợ − Có)"]);
            foreach (var b in rows)
            {
                var r = t.AddRow();
                r.Cells[0].AddParagraph(b.Account);
                r.Cells[1].AddParagraph(b.Name ?? "");
                Num(r, 2, b.Opening);
                Num(r, 3, b.Debit);
                Num(r, 4, b.Credit);
                Num(r, 5, b.Balance);
            }
            var tot = t.AddRow();
            tot.Format.Font.Bold = true;
            tot.Cells[1].AddParagraph("Cộng");
            Num(tot, 5, rows.Sum(b => b.Balance));
        }
        if (d.Live.Items.Count > 0)
        {
            P("Chứng từ nội bộ chưa đối ứng / chưa ghi sổ bên kia", true).Format.SpaceBefore = Unit.FromPoint(6);
            var t = NewTable([20, 40, 26, 40, 54], ["Ngày", "Đơn vị · chứng từ", "Số tiền", "Tình trạng", "Phiếu đối ứng / ghi chú"]);
            foreach (var i in d.Live.Items)
            {
                var r = t.AddRow();
                r.Cells[0].AddParagraph(i.Date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture));
                r.Cells[1].AddParagraph($"{i.CompanyCode} · {i.VoucherNo}");
                Num(r, 2, i.Amount);
                r.Cells[3].AddParagraph(i.StateName);
                r.Cells[4].AddParagraph(string.Join(" — ", new[] { i.TargetNo, i.Message }.Where(s => !string.IsNullOrEmpty(s))));
            }
        }
        P("").Format.SpaceBefore = Unit.FromPoint(6);
        foreach (var t in Tail(d)) P(t);
        var sign = sec.AddTable();
        sign.AddColumn(Unit.FromMillimeter(85));
        sign.AddColumn(Unit.FromMillimeter(85));
        var s1 = sign.AddRow();
        s1.Format.Alignment = ParagraphAlignment.Center;
        s1.Format.Font.Bold = true;
        s1.Cells[0].AddParagraph("ĐẠI DIỆN BÊN A");
        s1.Cells[1].AddParagraph("ĐẠI DIỆN BÊN B");
        var s2 = sign.AddRow();
        s2.Format.Alignment = ParagraphAlignment.Center;
        s2.Cells[0].AddParagraph($"Kế toán trưởng: {d.A.ChiefAccountant ?? ""}\n\n\n\nGiám đốc: {d.A.Director ?? ""}");
        s2.Cells[1].AddParagraph($"Kế toán trưởng: {d.B.ChiefAccountant ?? ""}\n\n\n\nGiám đốc: {d.B.Director ?? ""}");
        return Infrastructure.Pdf.Render(doc);
    }
}
