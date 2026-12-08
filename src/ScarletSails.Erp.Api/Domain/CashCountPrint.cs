using MigraDoc.DocumentObjectModel;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

public sealed record CashCountDoc(PrintCompany Company, string CountNo, DateTime Date, string? Time, string Account, decimal Book,
    IReadOnlyList<CashCount.Denom> Denominations, IReadOnlyList<CashCount.Member> Members, string? Reason, string? Conclusion, string? VoucherNo);

public static partial class VoucherPrint
{
    /// <summary>Bảng kiểm kê quỹ (dùng cho VND) — mẫu 08a-TT: số dư sổ quỹ, số kiểm kê thực tế theo mệnh giá, chênh lệch, lý do, kết luận, chữ ký.</summary>
    public static byte[] CashCountSheet(CashCountDoc d)
    {
        var doc = Pdf.NewDocument($"Kiểm kê quỹ {d.CountNo}");
        const double width = 190;
        var sec = Page(doc, 210, 297);
        Header(sec, d.Company, width, "08a - TT");

        var title = sec.AddParagraph("BẢNG KIỂM KÊ QUỸ");
        title.Format.Alignment = ParagraphAlignment.Center;
        title.Format.Font.Size = 15;
        title.Format.Font.Bold = true;
        title.Format.SpaceBefore = Unit.FromPoint(10);
        var sub = sec.AddParagraph($"(Dùng cho VND) — Số: {d.CountNo}");
        sub.Format.Alignment = ParagraphAlignment.Center;
        sub.Format.Font.Italic = true;
        sub.Format.SpaceAfter = Unit.FromPoint(8);

        sec.AddParagraph($"Hôm nay, vào {(string.IsNullOrWhiteSpace(d.Time) ? "..... giờ" : d.Time)} {DateWords(d.Date).ToLowerInvariant()}.");
        sec.AddParagraph("Chúng tôi gồm:");
        var members = d.Members.Where(m => !string.IsNullOrWhiteSpace(m.Name)).ToList();
        if (members.Count == 0) members = [new(null, null, "kế toán"), new(null, null, "thủ quỹ"), new(null, null, null)];
        foreach (var m in members)
        {
            var p = sec.AddParagraph($"   - Ông/Bà: {m.Name ?? "...................................."}");
            if (!string.IsNullOrWhiteSpace(m.Position)) p.AddText($", chức vụ: {m.Position}");
            p.AddText($", đại diện: {(string.IsNullOrWhiteSpace(m.Represent) ? "...................." : m.Represent)}");
        }
        var intro = sec.AddParagraph($"Cùng tiến hành kiểm kê quỹ tiền mặt (TK {d.Account}), kết quả như sau:");
        intro.Format.SpaceBefore = Unit.FromPoint(4);
        intro.Format.SpaceAfter = Unit.FromPoint(4);

        var t = Grid(sec,
        [
            ("STT", 14, ParagraphAlignment.Center), ("Diễn giải", 96, ParagraphAlignment.Left),
            ("Số lượng (tờ)", 32, ParagraphAlignment.Right), ("Số tiền", 48, ParagraphAlignment.Right),
        ]);
        void Row(string stt, string label, string qty, decimal? amount, bool bold = false)
        {
            var r = t.AddRow();
            r.Format.Font.Bold = bold;
            r.Cells[0].AddParagraph(stt);
            r.Cells[1].AddParagraph(label);
            r.Cells[2].AddParagraph(qty);
            r.Cells[3].AddParagraph(amount is decimal a ? Pdf.Money(a) : "");
        }
        var counted = CashCount.Total(d.Denominations);
        var diff = CashCount.Difference(d.Book, counted);
        Row("I", "Số dư theo sổ quỹ", "", d.Book, true);
        Row("II", "Số kiểm kê thực tế", "", counted, true);
        var k = 0;
        foreach (var x in d.Denominations.Where(x => x.Count > 0))
            Row($"{++k}", $"Loại {Pdf.Money(x.Value)} đ", Pdf.Money(x.Count), x.Value * x.Count);
        Row("III", "Chênh lệch (III = I − II)", "", diff, true);

        var reason = sec.AddParagraph();
        reason.Format.SpaceBefore = Unit.FromPoint(8);
        reason.AddText("- Lý do: + Thừa: ");
        reason.AddFormattedText(diff < 0 ? Pdf.Money(-diff) + " đ" : "—", TextFormat.Bold);
        reason.AddText("   + Thiếu: ");
        reason.AddFormattedText(diff > 0 ? Pdf.Money(diff) + " đ" : "—", TextFormat.Bold);
        if (!string.IsNullOrWhiteSpace(d.Reason)) sec.AddParagraph("   " + d.Reason);
        var c = sec.AddParagraph("- Kết luận sau khi kiểm kê quỹ: " + (string.IsNullOrWhiteSpace(d.Conclusion)
            ? (diff == 0 ? "Số tiền thực tế khớp với sổ quỹ." : "..............................................................")
            : d.Conclusion));
        c.Format.SpaceBefore = Unit.FromPoint(3);
        if (d.VoucherNo is not null) sec.AddParagraph($"- Chênh lệch đã ghi nhận chờ xử lý theo phiếu {d.VoucherNo}.");

        var s = sec.AddTable();
        s.TopPadding = Unit.FromPoint(14);
        for (var i = 0; i < 3; i++) s.AddColumn(Unit.FromMillimeter(width / 3));
        var r1 = s.AddRow();
        var who = new[] { "KẾ TOÁN TRƯỞNG", "THỦ QUỸ", "NGƯỜI CHỊU TRÁCH NHIỆM KIỂM KÊ QUỸ" };
        for (var i = 0; i < 3; i++)
        {
            var p = r1.Cells[i].AddParagraph(who[i]);
            p.Format.Alignment = ParagraphAlignment.Center;
            p.Format.Font.Bold = true;
            var q = r1.Cells[i].AddParagraph("(Ký, họ tên)");
            q.Format.Alignment = ParagraphAlignment.Center;
            q.Format.Font.Italic = true;
            q.Format.Font.Size = 8;
        }
        var r2 = s.AddRow();
        r2.TopPadding = Unit.FromPoint(48);
        foreach (var (i, name) in new[] { (0, d.Company.ChiefAccountant), (1, d.Company.Cashier) })
        {
            var n = r2.Cells[i].AddParagraph(name ?? "");
            n.Format.Alignment = ParagraphAlignment.Center;
            n.Format.Font.Bold = true;
        }
        return Pdf.Render(doc);
    }
}
