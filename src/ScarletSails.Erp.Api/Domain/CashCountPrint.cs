using MigraDoc.DocumentObjectModel;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>
/// Phần ngoại tệ / vàng tiền tệ của bảng kiểm kê (mẫu 08b-TT): nguyên tệ trên sổ / đếm được, tỷ giá quy đổi chênh lệch.
/// Vàng (GoldUnit khác null): nguyên tệ là khối lượng theo đơn vị tính, tỷ giá là giá VNĐ / đơn vị.
/// </summary>
public sealed record CashCountForeignDoc(string Currency, int Decimals, decimal BookFc, decimal CountedFc, decimal? Rate, string? GoldUnit = null, string? Name = null);

public sealed record CashCountDoc(PrintCompany Company, string CountNo, DateTime Date, string? Time, string Account, decimal Book,
    IReadOnlyList<CashCount.Denom> Denominations, IReadOnlyList<CashCount.Member> Members, string? Reason, string? Conclusion, string? VoucherNo,
    CashCountForeignDoc? Foreign = null);

public static partial class VoucherPrint
{
    /// <summary>Bảng kiểm kê quỹ: VND theo mẫu 08a-TT, ngoại tệ và vàng tiền tệ theo mẫu 08b-TT.</summary>
    public static byte[] CashCountSheet(CashCountDoc d)
    {
        var doc = Pdf.NewDocument($"Kiểm kê quỹ {d.CountNo}");
        const double width = 190;
        var sec = Page(doc, 210, 297);
        var f = d.Foreign;
        Header(sec, d.Company, width, f is null ? "08a - TT" : "08b - TT");

        var title = sec.AddParagraph("BẢNG KIỂM KÊ QUỸ");
        title.Format.Alignment = ParagraphAlignment.Center;
        title.Format.Font.Size = 15;
        title.Format.Font.Bold = true;
        title.Format.SpaceBefore = Unit.FromPoint(10);
        var sub = sec.AddParagraph(f is null ? $"(Dùng cho VND) — Số: {d.CountNo}" : $"(Dùng cho ngoại tệ, vàng tiền tệ) — Số: {d.CountNo}");
        sub.Format.Alignment = ParagraphAlignment.Center;
        sub.Format.Font.Italic = true;
        sub.Format.SpaceAfter = Unit.FromPoint(8);

        CountIntro(sec, d, f is null ? $"Cùng tiến hành kiểm kê quỹ tiền mặt (TK {d.Account}), kết quả như sau:"
            : f.GoldUnit is not null ? $"Cùng tiến hành kiểm kê quỹ vàng tiền tệ {f.Name ?? f.Currency} ({f.Currency}, TK {d.Account}), kết quả như sau:"
            : $"Cùng tiến hành kiểm kê quỹ ngoại tệ {f.Currency} (TK {d.Account}), kết quả như sau:");

        if (f is null) VndCountTable(sec, d);
        else ForeignCountTable(sec, d, f);

        CountSignatures(sec, width, f is null
            ? [("KẾ TOÁN TRƯỞNG", d.Company.ChiefAccountant), ("THỦ QUỸ", d.Company.Cashier), ("NGƯỜI CHỊU TRÁCH NHIỆM KIỂM KÊ QUỸ", null)]
            : [("THỦ QUỸ", d.Company.Cashier), ("KẾ TOÁN TRƯỞNG", d.Company.ChiefAccountant), ("NGƯỜI CHỊU TRÁCH NHIỆM KIỂM KÊ QUỸ", null)]);
        return Pdf.Render(doc);
    }

    private static void CountIntro(Section sec, CashCountDoc d, string intro)
    {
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
        var p2 = sec.AddParagraph(intro);
        p2.Format.SpaceBefore = Unit.FromPoint(4);
        p2.Format.SpaceAfter = Unit.FromPoint(4);
    }

    private static void VndCountTable(Section sec, CashCountDoc d)
    {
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
        CountReason(sec, d, diff < 0 ? Pdf.Money(-diff) + " đ" : null, diff > 0 ? Pdf.Money(diff) + " đ" : null, diff == 0);
    }

    /// <summary>
    /// Mẫu 08b-TT: dòng I / II / III có nguyên tệ, tỷ giá, quy ra VNĐ; từng loại mệnh giá có số tờ × đơn giá = nguyên tệ.
    /// Vàng tiền tệ: ghi theo từng loại (khối lượng một cái) — số cái × khối lượng/cái = khối lượng, đơn giá VNĐ / đơn vị.
    /// </summary>
    private static void ForeignCountTable(Section sec, CashCountDoc d, CashCountForeignDoc f)
    {
        var x = CashCount.ForeignResult(f.BookFc, d.Book, f.CountedFc, f.Rate ?? 0);
        var gold = f.GoldUnit is not null;
        var unit = gold ? f.GoldUnit! : f.Currency;
        var t = Grid(sec,
        [
            ("STT", 10, ParagraphAlignment.Center), ("Diễn giải", 48, ParagraphAlignment.Left), ("ĐVT", 14, ParagraphAlignment.Center),
            ("Số lượng", 20, ParagraphAlignment.Right), (gold ? "Khối lượng / cái" : "Đơn giá", 20, ParagraphAlignment.Right),
            (gold ? $"Khối lượng ({unit})" : $"Nguyên tệ ({f.Currency})", 26, ParagraphAlignment.Right),
            (gold ? $"Đơn giá (đ/{unit})" : "Tỷ giá", 22, ParagraphAlignment.Right), ("Quy ra VNĐ", 30, ParagraphAlignment.Right),
        ]);
        string Fc(decimal v) => FcText(v, f.Decimals);
        void Row(string stt, string label, string unit, string qty, string price, decimal? fc, decimal? rate, decimal? vnd, bool bold = false)
        {
            var r = t.AddRow();
            r.Format.Font.Bold = bold;
            string[] cells = [stt, label, unit, qty, price, fc is decimal a ? Fc(a) : "", rate is decimal rr ? RateText(rr) : "", vnd is decimal v ? Pdf.Money(v) : ""];
            for (var i = 0; i < cells.Length; i++) r.Cells[i].AddParagraph(cells[i]);
        }
        decimal? Avg(decimal fc, decimal vnd) => fc > 0 && vnd > 0 ? decimal.Round(vnd / fc, 4, MidpointRounding.AwayFromZero) : null;
        Row("I", "Số dư theo sổ quỹ", unit, "x", "x", f.BookFc, Avg(f.BookFc, d.Book), d.Book, true);
        Row("II", "Số kiểm kê thực tế", unit, "x", "x", f.CountedFc, Avg(f.CountedFc, x.CountedVnd), x.CountedVnd, true);
        var k = 0;
        foreach (var n in d.Denominations.Where(n => n.Count > 0))
            Row($"{++k}", gold ? $"- {f.Name ?? f.Currency} loại {Pdf.Money(n.Value, f.Decimals)} {unit}" : $"- Loại {Pdf.Money(n.Value, f.Decimals)} {f.Currency}",
                gold ? "cái" : "tờ", Pdf.Money(n.Count), Pdf.Money(n.Value, f.Decimals), n.Value * n.Count, null, null);
        Row("III", "Chênh lệch (III = I − II)", unit, "x", "x", x.DiffFc, x.DiffFc != 0 ? f.Rate : null, x.DiffVnd, true);

        if (x.DiffFc != 0)
        {
            var note = sec.AddParagraph(gold
                ? $"Chênh lệch quy ra VNĐ theo đơn giá {RateText(f.Rate ?? 0)} đ/{unit}; số thực tế quy ra VNĐ = số trên sổ − chênh lệch."
                : $"Chênh lệch quy ra VNĐ theo tỷ giá {RateText(f.Rate ?? 0)} đ/{f.Currency}; số thực tế quy ra VNĐ = số trên sổ − chênh lệch.");
            note.Format.Font.Italic = true;
            note.Format.Font.Size = 8;
            note.Format.SpaceBefore = Unit.FromPoint(2);
        }
        string Amount(decimal fc, decimal vnd) => $"{Fc(fc)} {unit} ({Pdf.Money(vnd)} đ)";
        CountReason(sec, d, x.DiffFc < 0 ? Amount(-x.DiffFc, -x.DiffVnd) : null, x.DiffFc > 0 ? Amount(x.DiffFc, x.DiffVnd) : null, x.DiffFc == 0);
    }

    private static void CountReason(Section sec, CashCountDoc d, string? surplus, string? shortage, bool matched)
    {
        var reason = sec.AddParagraph();
        reason.Format.SpaceBefore = Unit.FromPoint(8);
        reason.AddText("- Lý do: + Thừa: ");
        reason.AddFormattedText(surplus ?? "—", TextFormat.Bold);
        reason.AddText("   + Thiếu: ");
        reason.AddFormattedText(shortage ?? "—", TextFormat.Bold);
        if (!string.IsNullOrWhiteSpace(d.Reason)) sec.AddParagraph("   " + d.Reason);
        var c = sec.AddParagraph("- Kết luận sau khi kiểm kê quỹ: " + (string.IsNullOrWhiteSpace(d.Conclusion)
            ? (matched ? "Số tiền thực tế khớp với sổ quỹ." : "..............................................................")
            : d.Conclusion));
        c.Format.SpaceBefore = Unit.FromPoint(3);
        if (d.VoucherNo is not null) sec.AddParagraph($"- Chênh lệch đã ghi nhận chờ xử lý theo phiếu {d.VoucherNo}.");
    }

    private static void CountSignatures(Section sec, double width, (string Title, string? Name)[] who)
    {
        var s = sec.AddTable();
        s.TopPadding = Unit.FromPoint(14);
        for (var i = 0; i < who.Length; i++) s.AddColumn(Unit.FromMillimeter(width / who.Length));
        var r1 = s.AddRow();
        for (var i = 0; i < who.Length; i++)
        {
            var p = r1.Cells[i].AddParagraph(who[i].Title);
            p.Format.Alignment = ParagraphAlignment.Center;
            p.Format.Font.Bold = true;
            var q = r1.Cells[i].AddParagraph("(Ký, họ tên)");
            q.Format.Alignment = ParagraphAlignment.Center;
            q.Format.Font.Italic = true;
            q.Format.Font.Size = 8;
        }
        var r2 = s.AddRow();
        r2.TopPadding = Unit.FromPoint(48);
        for (var i = 0; i < who.Length; i++)
        {
            var n = r2.Cells[i].AddParagraph(who[i].Name ?? "");
            n.Format.Alignment = ParagraphAlignment.Center;
            n.Format.Font.Bold = true;
        }
    }

    /// <summary>Số nguyên tệ đủ số lẻ của loại tiền: 1.250,00.</summary>
    private static string FcText(decimal v, int decimals)
        => v.ToString(decimals <= 0 ? "#,##0" : "#,##0." + new string('0', Math.Min(decimals, 2)), Pdf.Vn);

    private static string RateText(decimal v) => v.ToString("#,##0.####", Pdf.Vn);
}
