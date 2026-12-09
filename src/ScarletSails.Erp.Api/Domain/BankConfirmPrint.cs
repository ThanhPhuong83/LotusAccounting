using MigraDoc.DocumentObjectModel;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Bảng đối chiếu số dư tiền gửi ngân hàng (VNĐ / ngoại tệ / vàng — GoldUnit khác null: nguyên tệ là khối lượng).</summary>
public sealed record BankConfirmDoc(PrintCompany Company, string No, DateTime Date, string Bank, string Account, string Currency, string CurrencyName,
    int Decimals, string? GoldUnit, decimal BookFc, decimal Book, decimal ConfirmedFc, decimal Confirmed, decimal? Rate, string? Reference,
    string? Reason, string? Conclusion, string? VoucherNo, string? Maker);

public static partial class VoucherPrint
{
    /// <summary>Bảng đối chiếu số dư sổ kế toán với số ngân hàng xác nhận, chênh lệch, lý do, hướng xử lý (1388 / 3388), chữ ký.</summary>
    public static byte[] BankConfirmSheet(BankConfirmDoc d)
    {
        var doc = Pdf.NewDocument($"Đối chiếu số dư {d.No}");
        const double width = 190;
        var sec = Page(doc, 210, 297);
        Header(sec, d.Company, width, null);
        var gold = d.GoldUnit is not null;
        var foreign = d.Currency != "VND";

        var title = sec.AddParagraph(gold ? "BẢNG ĐỐI CHIẾU SỐ DƯ VÀNG GỬI NGÂN HÀNG" : "BẢNG ĐỐI CHIẾU SỐ DƯ TIỀN GỬI NGÂN HÀNG");
        title.Format.Alignment = ParagraphAlignment.Center;
        title.Format.Font.Size = 14;
        title.Format.Font.Bold = true;
        title.Format.SpaceBefore = Unit.FromPoint(10);
        var sub = sec.AddParagraph($"{DateWords(d.Date)} — Số: {d.No}");
        sub.Format.Alignment = ParagraphAlignment.Center;
        sub.Format.Font.Italic = true;
        sub.Format.SpaceAfter = Unit.FromPoint(8);

        sec.AddParagraph($"Tài khoản ngân hàng: {d.Bank}");
        sec.AddParagraph($"Tài khoản kế toán: {d.Account}");
        sec.AddParagraph(gold ? $"Loại vàng: {d.CurrencyName} ({d.Currency}) — đơn vị tính: {d.GoldUnit}"
            : foreign ? $"Loại tiền: {d.CurrencyName} ({d.Currency})" : "Loại tiền: VNĐ");
        var basis = sec.AddParagraph($"Căn cứ số dư ngân hàng: {(string.IsNullOrWhiteSpace(d.Reference) ? "thư xác nhận / sao kê của ngân hàng" : d.Reference)}");
        basis.Format.SpaceAfter = Unit.FromPoint(6);

        var unit = gold ? d.GoldUnit! : d.Currency;
        string Fc(decimal v) => FcText(v, d.Decimals);
        decimal? Avg(decimal fc, decimal vnd) => fc > 0 && vnd > 0 ? decimal.Round(vnd / fc, 4, MidpointRounding.AwayFromZero) : null;
        var diffFc = d.BookFc - d.ConfirmedFc;
        var diff = d.Book - d.Confirmed;
        if (foreign)
        {
            var t = Grid(sec,
            [
                ("STT", 12, ParagraphAlignment.Center), ("Chỉ tiêu", 72, ParagraphAlignment.Left),
                (gold ? $"Khối lượng ({unit})" : $"Nguyên tệ ({unit})", 34, ParagraphAlignment.Right),
                (gold ? $"Đơn giá (đ/{unit})" : "Tỷ giá", 32, ParagraphAlignment.Right), ("Quy ra VNĐ", 40, ParagraphAlignment.Right),
            ]);
            void Row(string stt, string label, decimal fc, decimal? rate, decimal vnd, bool bold)
            {
                var r = t.AddRow();
                r.Format.Font.Bold = bold;
                string[] cells = [stt, label, Fc(fc), rate is decimal x ? RateText(x) : "", Pdf.Money(vnd)];
                for (var i = 0; i < cells.Length; i++) r.Cells[i].AddParagraph(cells[i]);
            }
            Row("I", "Số dư theo sổ kế toán", d.BookFc, Avg(d.BookFc, d.Book), d.Book, true);
            Row("II", "Số dư theo xác nhận của ngân hàng", d.ConfirmedFc, Avg(d.ConfirmedFc, d.Confirmed), d.Confirmed, true);
            Row("III", "Chênh lệch (III = I − II)", diffFc, diffFc != 0 ? d.Rate : null, diff, true);
            if (diffFc != 0)
            {
                var note = sec.AddParagraph($"Chênh lệch quy ra VNĐ theo {(gold ? "đơn giá" : "tỷ giá")} {RateText(d.Rate ?? 0)} đ/{unit}; số theo ngân hàng quy ra VNĐ = số trên sổ − chênh lệch.");
                note.Format.Font.Italic = true;
                note.Format.Font.Size = 8;
                note.Format.SpaceBefore = Unit.FromPoint(2);
            }
        }
        else
        {
            var t = Grid(sec, [("STT", 14, ParagraphAlignment.Center), ("Chỉ tiêu", 120, ParagraphAlignment.Left), ("Số tiền (VNĐ)", 56, ParagraphAlignment.Right)]);
            foreach (var (stt, label, v) in new[] { ("I", "Số dư theo sổ kế toán", d.Book), ("II", "Số dư theo xác nhận của ngân hàng", d.Confirmed), ("III", "Chênh lệch (III = I − II)", diff) })
            {
                var r = t.AddRow();
                r.Format.Font.Bold = true;
                r.Cells[0].AddParagraph(stt);
                r.Cells[1].AddParagraph(label);
                r.Cells[2].AddParagraph(Pdf.Money(v));
            }
        }

        var matched = foreign ? diffFc == 0 : diff == 0;
        string Amount(decimal fc, decimal vnd) => foreign ? $"{Fc(fc)} {unit} ({Pdf.Money(vnd)} đ)" : $"{Pdf.Money(vnd)} đ";
        var res = sec.AddParagraph();
        res.Format.SpaceBefore = Unit.FromPoint(8);
        res.AddText("- Kết quả: ");
        res.AddFormattedText(matched ? "số dư trên sổ khớp số ngân hàng xác nhận."
            : (foreign ? diffFc : diff) > 0 ? $"sổ lớn hơn số ngân hàng {Amount(diffFc, diff)}." : $"sổ nhỏ hơn số ngân hàng {Amount(-diffFc, -diff)}.", TextFormat.Bold);
        sec.AddParagraph("- Lý do chênh lệch: " + (string.IsNullOrWhiteSpace(d.Reason) ? (matched ? "—" : "..............................................................") : d.Reason));
        sec.AddParagraph("- Kết luận: " + (string.IsNullOrWhiteSpace(d.Conclusion) ? (matched ? "Số dư khớp đúng." : "..............................................................") : d.Conclusion));
        if (d.VoucherNo is not null) sec.AddParagraph($"- Chênh lệch đã ghi theo số ngân hàng, chờ xử lý theo chứng từ {d.VoucherNo}.");
        else if (!matched)
            sec.AddParagraph("- Hướng xử lý: chênh lệch chưa rõ nguyên nhân ghi theo số ngân hàng — sổ lớn hơn ghi Nợ TK 1388, sổ nhỏ hơn ghi Có TK 3388, tiếp tục đối chiếu để xử lý.");

        CountSignatures(sec, width, [("NGƯỜI LẬP", d.Maker), ("KẾ TOÁN TRƯỞNG", d.Company.ChiefAccountant), ("GIÁM ĐỐC", d.Company.Director)]);
        return Pdf.Render(doc);
    }
}
