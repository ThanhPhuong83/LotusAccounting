using System.Globalization;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

public sealed record PrintCompany(string? Name, string? Address, string? TaxCode, string? Director, string? ChiefAccountant, string? Cashier);

public sealed record VoucherPrintLine(string? Description, string Debit, string Credit, decimal Amount, decimal AmountVnd, string? Partner);

public sealed record VoucherPrintDoc(PrintCompany Company, string Type, string No, DateTime Date, string? PartnerCode, string? PartnerName,
    string? PartnerAddress, string? Contact, string? Description, string Currency, decimal ExchangeRate, decimal Total, decimal TotalVnd,
    int? Attachments, string? BankAccount, string? CreatedBy, IReadOnlyList<VoucherPrintLine> Lines, string? GoldUnit = null);

public sealed record TradePrintLine(string ItemCode, string ItemName, string? Unit, string? Description, decimal Quantity, decimal Price, decimal Amount,
    decimal Discount, decimal? VatRate, decimal Vat, string? FromWh, string? ToWh);

public sealed record TradePrintDoc(PrintCompany Company, string Type, string No, DateTime Date, string? PartnerName, string? PartnerTaxCode,
    string? PartnerAddress, string? Contact, string? Description, string? InvoiceSeries, string? InvoiceNo, DateTime? InvoiceDate,
    decimal TotalGoods, decimal TotalDiscount, decimal TotalVat, decimal TotalPayment, decimal TotalCost, string? Debits, string? Credits,
    string? CreatedBy, IReadOnlyList<TradePrintLine> Lines);

/// <summary>
/// Mẫu in chứng từ dựng PDF ở máy chủ (giống nhau mọi máy, không phụ thuộc trình duyệt): phiếu thu / phiếu chi (01-TT, 02-TT,
/// khổ A5 ngang), giấy báo nợ / có, phiếu kế toán, chứng từ hàng hoá (hoá đơn bán, phiếu nhập / xuất kho, chuyển kho…).
/// </summary>
public static partial class VoucherPrint
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static (string Title, string? FormNo) VoucherTitle(string type) => type switch
    {
        "PT" => ("PHIẾU THU", "01-TT"),
        "PC" => ("PHIẾU CHI", "02-TT"),
        "BC" => ("GIẤY BÁO CÓ", null),
        "BN" => ("GIẤY BÁO NỢ", null),
        _ => ("PHIẾU KẾ TOÁN", null),
    };

    public static (string Title, string Side, bool Priced, bool Vat) TradeTitle(string type) => type switch
    {
        "HD" => ("HOÁ ĐƠN BÁN HÀNG", "sale", true, true),
        "TL" => ("PHIẾU NHẬP HÀNG BÁN BỊ TRẢ LẠI", "sale", true, true),
        "MH" => ("PHIẾU NHẬP KHO MUA HÀNG", "purchase", true, true),
        "TM" => ("PHIẾU XUẤT TRẢ LẠI HÀNG MUA", "purchase", true, true),
        "NK" => ("PHIẾU NHẬP KHO", "stock", true, false),
        "XK" => ("PHIẾU XUẤT KHO", "stock", false, false),
        "CK" => ("PHIẾU XUẤT KHO KIÊM VẬN CHUYỂN NỘI BỘ", "stock", false, false),
        "CP" => ("CHỨNG TỪ CHI PHÍ MUA HÀNG", "purchase", false, true),
        _ => ("CHỨNG TỪ", "stock", false, false),
    };

    private static string DateWords(DateTime d) => $"Ngày {d:dd} tháng {d:MM} năm {d:yyyy}";
    private static string Qty(decimal v) => v == decimal.Truncate(v) ? Pdf.Money(v) : Pdf.Money(v, 3);

    private static Section Page(Document doc, double widthMm, double heightMm)
    {
        var s = doc.AddSection();
        s.PageSetup = doc.DefaultPageSetup.Clone();
        s.PageSetup.Orientation = Orientation.Portrait;
        s.PageSetup.PageWidth = Unit.FromMillimeter(widthMm);
        s.PageSetup.PageHeight = Unit.FromMillimeter(heightMm);
        s.PageSetup.LeftMargin = s.PageSetup.RightMargin = Unit.FromMillimeter(10);
        s.PageSetup.TopMargin = s.PageSetup.BottomMargin = Unit.FromMillimeter(9);
        return s;
    }

    private static void Header(Section sec, PrintCompany c, double widthMm, string? formNo)
    {
        var t = sec.AddTable();
        t.AddColumn(Unit.FromMillimeter(widthMm * 0.62));
        t.AddColumn(Unit.FromMillimeter(widthMm * 0.38));
        var r = t.AddRow();
        r.Cells[0].AddParagraph().AddFormattedText(c.Name ?? "", TextFormat.Bold);
        if (!string.IsNullOrWhiteSpace(c.Address)) r.Cells[0].AddParagraph(c.Address);
        if (!string.IsNullOrWhiteSpace(c.TaxCode)) r.Cells[0].AddParagraph($"MST: {c.TaxCode}");
        if (formNo is not null)
        {
            var p = r.Cells[1].AddParagraph();
            p.AddFormattedText($"Mẫu số {formNo}", TextFormat.Bold);
            p.Format.Alignment = ParagraphAlignment.Center;
        }
    }

    /// <summary>Tiêu đề ở giữa, ô Số / Nợ / Có bên phải.</summary>
    private static void TitleRow(Section sec, double widthMm, string title, DateTime date, IEnumerable<string> right)
    {
        var t = sec.AddTable();
        t.TopPadding = Unit.FromPoint(6);
        t.AddColumn(Unit.FromMillimeter(widthMm * 0.25));
        t.AddColumn(Unit.FromMillimeter(widthMm * 0.5));
        t.AddColumn(Unit.FromMillimeter(widthMm * 0.25));
        var r = t.AddRow();
        var h = r.Cells[1].AddParagraph(title);
        h.Format.Alignment = ParagraphAlignment.Center;
        h.Format.Font.Size = 15;
        h.Format.Font.Bold = true;
        var d = r.Cells[1].AddParagraph(DateWords(date));
        d.Format.Alignment = ParagraphAlignment.Center;
        d.Format.Font.Italic = true;
        foreach (var line in right) r.Cells[2].AddParagraph(line);
    }

    private static void Field(Section sec, string label, string? value, bool bold = false, bool italic = false)
    {
        var p = sec.AddParagraph();
        p.Format.SpaceBefore = Unit.FromPoint(2);
        p.AddText(label + ": ");
        var f = p.AddFormattedText(value ?? "");
        f.Bold = bold;
        f.Italic = italic;
    }

    private static void Signers(Section sec, double widthMm, DateTime date, (string Role, string? Name)[] who)
    {
        var dp = sec.AddParagraph(DateWords(date));
        dp.Format.Alignment = ParagraphAlignment.Right;
        dp.Format.Font.Italic = true;
        dp.Format.SpaceBefore = Unit.FromPoint(6);
        var t = sec.AddTable();
        foreach (var _ in who) t.AddColumn(Unit.FromMillimeter(widthMm / who.Length));
        var r1 = t.AddRow();
        var r2 = t.AddRow();
        var r3 = t.AddRow();
        r3.TopPadding = Unit.FromPoint(38);
        for (var i = 0; i < who.Length; i++)
        {
            var a = r1.Cells[i].AddParagraph();
            a.AddFormattedText(who[i].Role, TextFormat.Bold);
            a.Format.Alignment = ParagraphAlignment.Center;
            var b = r2.Cells[i].AddParagraph("(Ký, họ tên)");
            b.Format.Alignment = ParagraphAlignment.Center;
            b.Format.Font.Italic = true;
            b.Format.Font.Size = 8;
            var c = r3.Cells[i].AddParagraph(who[i].Name ?? "");
            c.Format.Alignment = ParagraphAlignment.Center;
            c.Format.Font.Bold = true;
        }
    }

    private static Table Grid(Section sec, (string Head, double Mm, ParagraphAlignment Align)[] cols)
    {
        var t = sec.AddTable();
        t.Borders.Width = 0.5;
        t.LeftPadding = t.RightPadding = Unit.FromPoint(3);
        t.TopPadding = t.BottomPadding = Unit.FromPoint(1.5);
        foreach (var c in cols) t.AddColumn(Unit.FromMillimeter(c.Mm)).Format.Alignment = c.Align;
        var h = t.AddRow();
        h.HeadingFormat = true;
        h.Format.Font.Bold = true;
        h.Shading.Color = new Color(242, 242, 242);
        h.VerticalAlignment = VerticalAlignment.Center;
        for (var i = 0; i < cols.Length; i++) h.Cells[i].AddParagraph(cols[i].Head).Format.Alignment = ParagraphAlignment.Center;
        return t;
    }

    public static byte[] Voucher(VoucherPrintDoc d)
    {
        var (title, formNo) = VoucherTitle(d.Type);
        var cash = d.Type is "PT" or "PC";
        var doc = Pdf.NewDocument($"{title} {d.No}");
        doc.Styles[StyleNames.Normal]!.Font.Size = cash ? 9.5 : 9;
        var (w, h) = cash ? (210.0, 148.0) : (210.0, 297.0);
        var width = w - 20;
        var sec = Page(doc, w, h);
        Header(sec, d.Company, width, formNo);
        // Vàng tiền tệ: số tiền in bằng VNĐ, ghi kèm khối lượng × đơn giá (nguyên tệ của chứng từ vàng là khối lượng).
        var gold = d.GoldUnit is not null;
        var foreign = d.Currency != "VND" && !gold;
        var debits = string.Join(", ", d.Lines.Select(l => l.Debit).Distinct());
        var credits = string.Join(", ", d.Lines.Select(l => l.Credit).Distinct());
        var amount = foreign ? d.Total : d.TotalVnd;
        var goldNote = gold ? $" (vàng {d.Currency}: {Pdf.Money(d.Total, 2)} {d.GoldUnit} × {Pdf.Money(d.ExchangeRate, 2)} đ/{d.GoldUnit})" : "";
        if (cash)
        {
            TitleRow(sec, width, title, d.Date, ["Quyển số: ........", $"Số: {d.No}", $"Nợ: {debits}", $"Có: {credits}"]);
            Field(sec, d.Type == "PT" ? "Họ và tên người nộp tiền" : "Họ và tên người nhận tiền", d.Contact ?? d.PartnerName, bold: true);
            Field(sec, "Địa chỉ", d.PartnerAddress ?? d.PartnerName ?? "");
            Field(sec, d.Type == "PT" ? "Lý do nộp" : "Lý do chi", d.Description);
            Field(sec, "Số tiền", $"{Pdf.Money(amount, foreign ? 2 : 0)} {(gold ? "VND" : d.Currency)}"
                + (foreign ? $" (tỷ giá {Pdf.Money(d.ExchangeRate, 2)} = {Pdf.Money(d.TotalVnd)} VND)" : goldNote), bold: true);
            Field(sec, "Viết bằng chữ", VnWords.Amount(amount, gold ? "VND" : d.Currency), italic: true);
            Field(sec, "Kèm theo", $"{(d.Attachments is > 0 ? d.Attachments.Value.ToString(Inv) : "........")} chứng từ gốc.");
            Signers(sec, width, d.Date,
            [
                ("Giám đốc", d.Company.Director), ("Kế toán trưởng", d.Company.ChiefAccountant),
                (d.Type == "PT" ? "Người nộp tiền" : "Người nhận tiền", d.Contact), ("Người lập phiếu", d.CreatedBy), ("Thủ quỹ", d.Company.Cashier),
            ]);
        }
        else
        {
            TitleRow(sec, width, title, d.Date, [$"Số: {d.No}"]);
            if (!string.IsNullOrWhiteSpace(d.PartnerName)) Field(sec, "Đối tượng", (d.PartnerCode is null ? "" : d.PartnerCode + " - ") + d.PartnerName, bold: true);
            if (!string.IsNullOrWhiteSpace(d.BankAccount)) Field(sec, "Tài khoản ngân hàng", d.BankAccount);
            Field(sec, "Diễn giải", d.Description);
            sec.AddParagraph().Format.SpaceAfter = Unit.FromPoint(3);
            var showFc = foreign || gold;
            var cols = new List<(string, double, ParagraphAlignment)> { ("Diễn giải", showFc ? 66 : 86, ParagraphAlignment.Left), ("TK Nợ", 18, ParagraphAlignment.Center), ("TK Có", 18, ParagraphAlignment.Center) };
            if (showFc) cols.Add((gold ? $"Khối lượng ({d.GoldUnit})" : "Nguyên tệ", 24, ParagraphAlignment.Right));
            cols.Add(("Số tiền (VND)", 30, ParagraphAlignment.Right));
            cols.Add(("Đối tượng", 20, ParagraphAlignment.Left));
            var t = Grid(sec, [.. cols]);
            foreach (var l in d.Lines)
            {
                var r = t.AddRow();
                var i = 0;
                r.Cells[i++].AddParagraph(l.Description ?? d.Description ?? "");
                r.Cells[i++].AddParagraph(l.Debit);
                r.Cells[i++].AddParagraph(l.Credit);
                if (showFc) r.Cells[i++].AddParagraph(Pdf.Money(l.Amount, 2));
                r.Cells[i++].AddParagraph(Pdf.Money(l.AmountVnd));
                r.Cells[i].AddParagraph(l.Partner ?? "");
            }
            var s = t.AddRow();
            s.Format.Font.Bold = true;
            s.Cells[0].MergeRight = 2;
            s.Cells[0].AddParagraph("Cộng");
            var k = 3;
            if (showFc) s.Cells[k++].AddParagraph(Pdf.Money(d.Total, 2));
            s.Cells[k].AddParagraph(Pdf.Money(d.TotalVnd));
            Field(sec, "Bằng chữ", VnWords.Amount(d.TotalVnd), italic: true);
            Signers(sec, width, d.Date, [("Người lập", d.CreatedBy), ("Kế toán trưởng", d.Company.ChiefAccountant), ("Giám đốc", d.Company.Director)]);
        }
        return Pdf.Render(doc);
    }

    public static byte[] Trade(TradePrintDoc d)
    {
        var (title, side, priced, vat) = TradeTitle(d.Type);
        var transfer = d.Type == "CK";
        var doc = Pdf.NewDocument($"{title} {d.No}");
        doc.Styles[StyleNames.Normal]!.Font.Size = 9;
        const double width = 190;
        var sec = Page(doc, 210, 297);
        var foot = sec.Footers.Primary.AddParagraph();
        foot.Format.Font.Size = 7.5;
        foot.Format.Alignment = ParagraphAlignment.Right;
        foot.AddText("Trang ");
        foot.AddPageField();
        foot.AddText("/");
        foot.AddNumPagesField();
        Header(sec, d.Company, width, null);
        var right = new List<string> { $"Số: {d.No}" };
        if (!string.IsNullOrWhiteSpace(d.Debits)) { right.Add($"Nợ: {d.Debits}"); right.Add($"Có: {d.Credits}"); }
        TitleRow(sec, width, title, d.Date, right);
        if (!string.IsNullOrWhiteSpace(d.PartnerName))
            Field(sec, side == "sale" ? "Khách hàng" : "Nhà cung cấp", d.PartnerName + (string.IsNullOrWhiteSpace(d.PartnerTaxCode) ? "" : $" — MST: {d.PartnerTaxCode}"), bold: true);
        if (!string.IsNullOrWhiteSpace(d.PartnerAddress)) Field(sec, "Địa chỉ", d.PartnerAddress);
        if (!string.IsNullOrWhiteSpace(d.InvoiceNo))
            Field(sec, "Hoá đơn", $"ký hiệu {d.InvoiceSeries} số {d.InvoiceNo}" + (d.InvoiceDate is DateTime idt ? $" ngày {idt.ToString("dd'/'MM'/'yyyy", Inv)}" : ""));
        Field(sec, "Diễn giải", d.Description);
        var whs = string.Join(", ", d.Lines.Select(l => l.FromWh).Where(x => x is not null).Distinct());
        if (!transfer && whs.Length > 0) Field(sec, d.Type is "MH" or "NK" or "TL" ? "Nhập tại kho" : "Xuất tại kho", whs);
        sec.AddParagraph().Format.SpaceAfter = Unit.FromPoint(3);

        var cols = new List<(string, double, ParagraphAlignment)>
        {
            ("STT", 9, ParagraphAlignment.Center), ("Tên hàng hoá, vật tư", 0, ParagraphAlignment.Left), ("Mã số", 18, ParagraphAlignment.Center),
            ("ĐVT", 12, ParagraphAlignment.Center),
        };
        if (transfer) cols.Add(("Kho xuất → nhận", 26, ParagraphAlignment.Center));
        cols.Add(("Số lượng", 17, ParagraphAlignment.Right));
        cols.Add(("Đơn giá", 21, ParagraphAlignment.Right));
        cols.Add(("Thành tiền", 25, ParagraphAlignment.Right));
        if (priced && vat) { cols.Add(("Chiết khấu", 18, ParagraphAlignment.Right)); cols.Add(("TS", 10, ParagraphAlignment.Center)); cols.Add(("Tiền thuế", 20, ParagraphAlignment.Right)); }
        var fixedMm = cols.Sum(c => c.Item2);
        cols[1] = (cols[1].Item1, width - fixedMm, cols[1].Item3);
        var t = Grid(sec, [.. cols]);
        var n = 0;
        foreach (var l in d.Lines)
        {
            var r = t.AddRow();
            var i = 0;
            r.Cells[i++].AddParagraph((++n).ToString(Inv));
            var name = r.Cells[i++].AddParagraph(l.ItemName);
            if (!string.IsNullOrWhiteSpace(l.Description) && l.Description != l.ItemName)
            {
                var ds = r.Cells[i - 1].AddParagraph(l.Description);
                ds.Format.Font.Italic = true;
                ds.Format.Font.Size = 8;
            }
            r.Cells[i++].AddParagraph(l.ItemCode);
            r.Cells[i++].AddParagraph(l.Unit ?? "");
            if (transfer) r.Cells[i++].AddParagraph($"{l.FromWh} → {l.ToWh}");
            r.Cells[i++].AddParagraph(Qty(l.Quantity));
            r.Cells[i++].AddParagraph(Pdf.Money(l.Price, priced ? 0 : 2));
            r.Cells[i++].AddParagraph(Pdf.Money(l.Amount));
            if (priced && vat)
            {
                r.Cells[i++].AddParagraph(Pdf.Money(l.Discount));
                r.Cells[i++].AddParagraph(l.VatRate is decimal vr ? vr.ToString("0.##", Inv) + "%" : "KCT");
                r.Cells[i].AddParagraph(Pdf.Money(l.Vat));
            }
        }
        var goodsCol = transfer ? 7 : 6;
        var sum = t.AddRow();
        sum.Format.Font.Bold = true;
        sum.Cells[0].MergeRight = goodsCol - 1;
        sum.Cells[0].AddParagraph("Cộng");
        sum.Cells[goodsCol].AddParagraph(Pdf.Money(priced ? d.TotalGoods : d.TotalCost));
        if (priced && vat)
        {
            sum.Cells[goodsCol + 1].AddParagraph(Pdf.Money(d.TotalDiscount));
            sum.Cells[goodsCol + 3].AddParagraph(Pdf.Money(d.TotalVat));
            var pay = t.AddRow();
            pay.Format.Font.Bold = true;
            pay.Cells[0].MergeRight = goodsCol - 1;
            pay.Cells[0].AddParagraph("Tổng tiền thanh toán");
            pay.Cells[goodsCol].MergeRight = 3;
            pay.Cells[goodsCol].AddParagraph(Pdf.Money(d.TotalPayment));
        }
        var total = priced ? (vat ? d.TotalPayment : d.TotalGoods) : d.TotalCost;
        Field(sec, "Tổng số tiền (viết bằng chữ)", VnWords.Amount(total), italic: true);
        Signers(sec, width, d.Date,
        [
            ("Người lập phiếu", d.CreatedBy),
            (side == "sale" ? "Người mua hàng" : side == "purchase" ? "Người giao hàng" : "Người nhận hàng", d.Contact),
            ("Thủ kho", null), ("Kế toán trưởng", d.Company.ChiefAccountant),
        ]);
        return Pdf.Render(doc);
    }
}
