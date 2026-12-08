using MigraDoc.DocumentObjectModel;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Một dòng phát sinh trong biên bản đối chiếu (gộp theo chứng từ).</summary>
public sealed record DebtConfirmLine(DateTime Date, string VoucherNo, string? InvoiceNo, string? Description, decimal Increase, decimal Decrease);

/// <param name="Payable">TK phải trả (33x): bên A (đơn vị) nợ bên B; ngược lại bên B nợ bên A.</param>
public sealed record DebtConfirmDoc(PrintCompany Company, string? CompanyPhone, string PartnerCode, string PartnerName, string? PartnerAddress,
    string? PartnerTaxCode, string Account, bool Payable, DateTime From, DateTime To, decimal Opening, IReadOnlyList<DebtConfirmLine> Lines);

public static partial class VoucherPrint
{
    /// <summary>
    /// Biên bản đối chiếu công nợ (A4 dọc): hai bên, số dư đầu kỳ, phát sinh tăng / giảm từng chứng từ, số dư cuối kỳ, kết luận bằng chữ, ký hai bên.
    /// Số dư dương = đối tượng nợ đơn vị (phải thu) / đơn vị nợ đối tượng (phải trả).
    /// </summary>
    public static byte[] DebtConfirmation(DebtConfirmDoc d)
    {
        var doc = Pdf.NewDocument($"Đối chiếu công nợ {d.PartnerCode}");
        const double width = 190;
        var sec = Page(doc, 210, 297);
        Header(sec, d.Company, width, null);

        var title = sec.AddParagraph("BIÊN BẢN ĐỐI CHIẾU CÔNG NỢ");
        title.Format.Alignment = ParagraphAlignment.Center;
        title.Format.Font.Size = 15;
        title.Format.Font.Bold = true;
        title.Format.SpaceBefore = Unit.FromPoint(10);
        var sub = sec.AddParagraph($"Từ ngày {Day(d.From)} đến ngày {Day(d.To)} — tài khoản {d.Account}");
        sub.Format.Alignment = ParagraphAlignment.Center;
        sub.Format.Font.Italic = true;
        sub.Format.SpaceAfter = Unit.FromPoint(8);

        void Party(string label, string? name, string? address, string? tax, string? extra)
        {
            var p = sec.AddParagraph();
            p.Format.SpaceBefore = Unit.FromPoint(3);
            p.AddFormattedText(label + ": ", TextFormat.Bold);
            p.AddFormattedText(name ?? "", TextFormat.Bold);
            if (!string.IsNullOrWhiteSpace(address)) sec.AddParagraph("Địa chỉ: " + address);
            if (!string.IsNullOrWhiteSpace(tax)) sec.AddParagraph("Mã số thuế: " + tax);
            if (!string.IsNullOrWhiteSpace(extra)) sec.AddParagraph(extra);
        }
        Party("Bên A", d.Company.Name, d.Company.Address, d.Company.TaxCode, string.IsNullOrWhiteSpace(d.CompanyPhone) ? null : "Điện thoại: " + d.CompanyPhone);
        Party("Bên B", $"{d.PartnerName} ({d.PartnerCode})", d.PartnerAddress, d.PartnerTaxCode, null);
        var intro = sec.AddParagraph("Hai bên cùng đối chiếu công nợ như sau:");
        intro.Format.SpaceBefore = Unit.FromPoint(6);
        intro.Format.SpaceAfter = Unit.FromPoint(4);

        var (inc, dec) = d.Payable ? ("Phát sinh tăng (Có)", "Phát sinh giảm (Nợ)") : ("Phát sinh tăng (Nợ)", "Phát sinh giảm (Có)");
        var t = Grid(sec,
        [
            ("Ngày", 20, ParagraphAlignment.Center), ("Chứng từ", 26, ParagraphAlignment.Left), ("Số HĐ", 18, ParagraphAlignment.Left),
            ("Diễn giải", 66, ParagraphAlignment.Left), (inc, 30, ParagraphAlignment.Right), (dec, 30, ParagraphAlignment.Right),
        ]);
        void Total(string label, decimal a, decimal b, bool bold = true)
        {
            var r = t.AddRow();
            r.Format.Font.Bold = bold;
            r.Cells[0].MergeRight = 3;
            r.Cells[0].AddParagraph(label);
            r.Cells[4].AddParagraph(a == 0 ? "" : Pdf.Money(a));
            r.Cells[5].AddParagraph(b == 0 ? "" : Pdf.Money(b));
        }
        Total($"Số dư đầu kỳ (ngày {Day(d.From)})", Math.Max(d.Opening, 0), Math.Max(-d.Opening, 0));
        foreach (var l in d.Lines)
        {
            var r = t.AddRow();
            r.Cells[0].AddParagraph(Day(l.Date));
            r.Cells[1].AddParagraph(l.VoucherNo);
            r.Cells[2].AddParagraph(l.InvoiceNo ?? "");
            r.Cells[3].AddParagraph(l.Description ?? "");
            r.Cells[4].AddParagraph(l.Increase == 0 ? "" : Pdf.Money(l.Increase));
            r.Cells[5].AddParagraph(l.Decrease == 0 ? "" : Pdf.Money(l.Decrease));
        }
        var totalInc = d.Lines.Sum(l => l.Increase);
        var totalDec = d.Lines.Sum(l => l.Decrease);
        Total("Cộng phát sinh trong kỳ", totalInc, totalDec);
        var closing = d.Opening + totalInc - totalDec;
        Total($"Số dư cuối kỳ (ngày {Day(d.To)})", Math.Max(closing, 0), Math.Max(-closing, 0));

        var debtor = (closing >= 0) == d.Payable ? "Bên A" : "Bên B";
        var creditor = debtor == "Bên A" ? "Bên B" : "Bên A";
        var c = sec.AddParagraph();
        c.Format.SpaceBefore = Unit.FromPoint(8);
        if (closing == 0) c.AddFormattedText($"Tính đến ngày {Day(d.To)}, hai bên không còn công nợ với nhau.", TextFormat.Bold);
        else
        {
            c.AddText($"Tính đến ngày {Day(d.To)}, {debtor} còn nợ {creditor} số tiền: ");
            c.AddFormattedText($"{Pdf.Money(Math.Abs(closing))} đồng", TextFormat.Bold);
            var w = sec.AddParagraph($"(Bằng chữ: {VnWords.Amount(Math.Abs(closing))})");
            w.Format.Font.Italic = true;
        }
        var note = sec.AddParagraph("Biên bản lập thành hai bản, mỗi bên giữ một bản. Nếu có chênh lệch, đề nghị Bên B ghi rõ số liệu và gửi lại "
                                    + "kèm chứng từ để hai bên cùng đối chiếu.");
        note.Format.SpaceBefore = Unit.FromPoint(6);

        var s = sec.AddTable();
        s.TopPadding = Unit.FromPoint(14);
        s.AddColumn(Unit.FromMillimeter(width / 2));
        s.AddColumn(Unit.FromMillimeter(width / 2));
        var r1 = s.AddRow();
        foreach (var (i, who) in new[] { (0, "ĐẠI DIỆN BÊN A"), (1, "ĐẠI DIỆN BÊN B") })
        {
            var p = r1.Cells[i].AddParagraph(who);
            p.Format.Alignment = ParagraphAlignment.Center;
            p.Format.Font.Bold = true;
            var q = r1.Cells[i].AddParagraph("(Ký, họ tên, đóng dấu)");
            q.Format.Alignment = ParagraphAlignment.Center;
            q.Format.Font.Italic = true;
            q.Format.Font.Size = 8;
        }
        var r2 = s.AddRow();
        r2.TopPadding = Unit.FromPoint(48);
        var n = r2.Cells[0].AddParagraph(d.Company.Director ?? "");
        n.Format.Alignment = ParagraphAlignment.Center;
        n.Format.Font.Bold = true;
        return Pdf.Render(doc);
    }

    private static string Day(DateTime d) => d.ToString("dd'/'MM'/'yyyy", Inv);
}
