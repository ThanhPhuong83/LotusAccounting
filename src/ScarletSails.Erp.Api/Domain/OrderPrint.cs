using MigraDoc.DocumentObjectModel;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

public sealed record OrderPrintLine(string ItemCode, string ItemName, string? Description, string? Unit, decimal Quantity, decimal Price, decimal Amount, decimal Discount,
    decimal? VatRate, decimal Vat, string? Warehouse);

/// <param name="Places">Nơi giao / xuất hàng: "tên kho, địa chỉ" của các kho ghi trên dòng.</param>
public sealed record OrderPrintDoc(PrintCompany Company, string? CompanyPhone, string? CompanyEmail, string Kind, string No, DateTime Date, DateTime? DeliveryDate, DateTime? ValidUntil,
    string PartnerName, string? PartnerTaxCode, string? PartnerAddress, string? PartnerPhone, string? PartnerContact, string? Description, string Currency, int Decimals,
    decimal TotalGoods, decimal TotalDiscount, decimal TotalVat, decimal Total, string? Salesperson, string? CreatedBy, IReadOnlyList<string> Places, IReadOnlyList<OrderPrintLine> Lines);

public sealed record QuoteRequestLine(string ItemCode, string ItemName, string? Description, string Unit, decimal Quantity, string? Place);

/// <param name="Date">Ngày gửi. Không có giá dự kiến: nhà cung cấp tự chào.</param>
public sealed record QuoteRequestDoc(PrintCompany Company, string? CompanyPhone, string? CompanyEmail, string No, DateTime Date, string PartnerName, string? PartnerTaxCode, string? PartnerAddress,
    string? PartnerContact, DateTime ReplyBy, DateTime? DeliveryDate, string? PaymentTerms, string? Sender, IReadOnlyList<QuoteRequestLine> Lines);

public static partial class VoucherPrint
{
    public static string OrderTitle(string kind) => kind switch { "PO" => "ĐƠN MUA HÀNG", "QT" => "BÁO GIÁ", "PR" => "ĐỀ NGHỊ MUA HÀNG", _ => "ĐƠN ĐẶT HÀNG" };

    /// <summary>Đơn đặt hàng, đơn mua hàng, báo giá, đề nghị mua hàng (khổ A4, tiền theo loại tiền của đơn) — không phải chứng từ kế toán, không có mẫu bắt buộc.</summary>
    public static byte[] Order(OrderPrintDoc d)
    {
        var title = OrderTitle(d.Kind);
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
        var contact = string.Join(" · ", new[] { d.CompanyPhone is { Length: > 0 } ph ? $"ĐT: {ph}" : null, d.CompanyEmail is { Length: > 0 } em ? $"Email: {em}" : null }.OfType<string>());
        if (contact.Length > 0) sec.AddParagraph(contact);
        TitleRow(sec, width, title, d.Date, [$"Số: {d.No}"]);
        string Day(DateTime x) => x.ToString("dd'/'MM'/'yyyy", Inv);
        Field(sec, d.Kind switch { "PO" => "Kính gửi nhà cung cấp", "QT" => "Kính gửi", "PR" => "Người đề nghị", _ => "Khách hàng" },
            d.PartnerName + (string.IsNullOrWhiteSpace(d.PartnerTaxCode) ? "" : $" — MST: {d.PartnerTaxCode}"), bold: true);
        if (d.Kind != "PR")
        {
            if (!string.IsNullOrWhiteSpace(d.PartnerAddress)) Field(sec, "Địa chỉ", d.PartnerAddress);
            var who = string.Join(" — ", new[] { d.PartnerContact, d.PartnerPhone }.Where(x => !string.IsNullOrWhiteSpace(x)));
            if (who.Length > 0) Field(sec, "Người liên hệ", who);
        }
        if (!string.IsNullOrWhiteSpace(d.Description)) Field(sec, "Nội dung", d.Description);
        if (d.DeliveryDate is DateTime dd) Field(sec, d.Kind == "PR" ? "Ngày cần hàng" : "Ngày giao hàng", Day(dd), bold: true);
        if (d.ValidUntil is DateTime vu) Field(sec, "Báo giá có hiệu lực đến", Day(vu), bold: true);
        // Nơi giao chỉ ghi cho bên mua / đề nghị mua: kho xuất của đơn bán là việc nội bộ.
        if (d.Kind is "PO" or "PR" && d.Places.Count > 0) Field(sec, "Giao hàng tại", string.Join("; ", d.Places));
        if (d.Kind is "SO" or "QT" && d.Salesperson is not null) Field(sec, "Nhân viên bán hàng", d.Salesperson);
        sec.AddParagraph().Format.SpaceAfter = Unit.FromPoint(3);

        var perLine = d.Kind is "PO" or "PR" && d.Places.Count > 1;
        var discCol = d.Lines.Any(l => l.Discount != 0);
        var cols = new List<(string, double, ParagraphAlignment)>
        {
            ("STT", 9, ParagraphAlignment.Center), ("Tên hàng hoá, dịch vụ", 0, ParagraphAlignment.Left), ("Mã hàng", 18, ParagraphAlignment.Center), ("ĐVT", 13, ParagraphAlignment.Center),
        };
        cols.Add(("Số lượng", 17, ParagraphAlignment.Right));
        cols.Add((d.Kind == "PR" ? "Giá dự kiến" : "Đơn giá", 22, ParagraphAlignment.Right));
        cols.Add(("Thành tiền", 25, ParagraphAlignment.Right));
        if (discCol) cols.Add(("Chiết khấu", 19, ParagraphAlignment.Right));
        cols.Add(("Thuế", 11, ParagraphAlignment.Center));
        cols.Add(("Tiền thuế", 21, ParagraphAlignment.Right));
        cols[1] = (cols[1].Item1, width - cols.Sum(c => c.Item2), cols[1].Item3);
        var t = Grid(sec, [.. cols]);
        var n = 0;
        foreach (var l in d.Lines)
        {
            var r = t.AddRow();
            var i = 0;
            r.Cells[i++].AddParagraph((++n).ToString(Inv));
            r.Cells[i++].AddParagraph(l.ItemName);
            // Giao nhiều nơi: nơi giao của dòng ghi dưới tên hàng (cột riêng làm tên hàng quá hẹp).
            foreach (var sub in new[] { l.Description == l.ItemName ? null : l.Description, perLine && l.Warehouse is not null ? $"Giao tại: {l.Warehouse}" : null }.Where(x => !string.IsNullOrWhiteSpace(x)))
            {
                var ds = r.Cells[i - 1].AddParagraph(sub!);
                ds.Format.Font.Italic = true;
                ds.Format.Font.Size = 8;
            }
            r.Cells[i++].AddParagraph(l.ItemCode);
            r.Cells[i++].AddParagraph(l.Unit ?? "");
            r.Cells[i++].AddParagraph(Qty(l.Quantity));
            r.Cells[i++].AddParagraph(Pdf.Money(l.Price, l.Price == decimal.Truncate(l.Price) ? d.Decimals : 2));
            r.Cells[i++].AddParagraph(Pdf.Money(l.Amount, d.Decimals));
            if (discCol) r.Cells[i++].AddParagraph(Pdf.Money(l.Discount, d.Decimals));
            r.Cells[i++].AddParagraph(l.VatRate is decimal vr ? vr.ToString("0.##", Inv) + "%" : "KCT");
            r.Cells[i].AddParagraph(Pdf.Money(l.Vat, d.Decimals));
        }
        void Sum(string label, decimal value)
        {
            var r = t.AddRow();
            r.Format.Font.Bold = true;
            r.Cells[0].MergeRight = cols.Count - 3;
            r.Cells[0].AddParagraph(label).Format.Alignment = ParagraphAlignment.Right;
            r.Cells[cols.Count - 2].MergeRight = 1;
            r.Cells[cols.Count - 2].AddParagraph(Pdf.Money(value, d.Decimals)).Format.Alignment = ParagraphAlignment.Right;
        }
        Sum("Cộng tiền hàng", d.TotalGoods);
        if (d.TotalDiscount != 0) Sum("Chiết khấu", d.TotalDiscount);
        Sum("Thuế GTGT", d.TotalVat);
        Sum($"Tổng cộng ({d.Currency})", d.Total);
        Field(sec, "Tổng số tiền (viết bằng chữ)", VnWords.Amount(d.Total, d.Currency), italic: true);
        Signers(sec, width, d.Date, d.Kind switch
        {
            "PR" => [("Người đề nghị", d.PartnerName), ("Phụ trách bộ phận", null), ("Giám đốc", d.Company.Director)],
            "PO" => [("Xác nhận của nhà cung cấp", null), ("Người lập", d.CreatedBy), ("Giám đốc", d.Company.Director)],
            "QT" => [("Khách hàng xác nhận", null), ("Người báo giá", d.Salesperson ?? d.CreatedBy), ("Giám đốc", d.Company.Director)],
            _ => [("Khách hàng", null), ("Người lập", d.CreatedBy), ("Giám đốc", d.Company.Director)],
        });
        return Pdf.Render(doc);
    }

    /// <summary>Yêu cầu báo giá gửi một nhà cung cấp (260): cột đơn giá, thuế, thành tiền để trống cho nhà cung cấp điền.</summary>
    public static byte[] QuoteRequest(QuoteRequestDoc d)
    {
        var doc = Pdf.NewDocument($"YÊU CẦU BÁO GIÁ {d.No}");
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
        var contact = string.Join(" · ", new[] { d.CompanyPhone is { Length: > 0 } ph ? $"ĐT: {ph}" : null, d.CompanyEmail is { Length: > 0 } em ? $"Email: {em}" : null }.OfType<string>());
        if (contact.Length > 0) sec.AddParagraph(contact);
        TitleRow(sec, width, "YÊU CẦU BÁO GIÁ", d.Date, [$"Số: {d.No}"]);
        string Day(DateTime x) => x.ToString("dd'/'MM'/'yyyy", Inv);
        Field(sec, "Kính gửi nhà cung cấp", d.PartnerName + (string.IsNullOrWhiteSpace(d.PartnerTaxCode) ? "" : $" — MST: {d.PartnerTaxCode}"), bold: true);
        if (!string.IsNullOrWhiteSpace(d.PartnerAddress)) Field(sec, "Địa chỉ", d.PartnerAddress);
        if (!string.IsNullOrWhiteSpace(d.PartnerContact)) Field(sec, "Người liên hệ", d.PartnerContact);
        Field(sec, "Trả lời trước ngày", Day(d.ReplyBy), bold: true);
        if (d.DeliveryDate is DateTime dd) Field(sec, "Ngày cần hàng", Day(dd));
        var places = d.Lines.Select(l => l.Place).OfType<string>().Distinct().ToList();
        if (places.Count > 0) Field(sec, "Giao hàng tại", string.Join("; ", places));
        if (d.PaymentTerms is not null) Field(sec, "Điều khoản thanh toán", d.PaymentTerms);
        sec.AddParagraph().Format.SpaceAfter = Unit.FromPoint(3);
        var t = Grid(sec, [("STT", 9, ParagraphAlignment.Center), ("Tên hàng hoá, dịch vụ", 64, ParagraphAlignment.Left), ("Mã hàng", 18, ParagraphAlignment.Center), ("ĐVT", 13, ParagraphAlignment.Center),
            ("Số lượng", 18, ParagraphAlignment.Right), ("Đơn giá chưa thuế", 26, ParagraphAlignment.Right), ("Thuế GTGT", 14, ParagraphAlignment.Center), ("Thành tiền", 28, ParagraphAlignment.Right)]);
        var n = 0;
        foreach (var l in d.Lines)
        {
            var r = t.AddRow();
            r.Cells[0].AddParagraph((++n).ToString(Inv));
            r.Cells[1].AddParagraph(l.ItemName);
            foreach (var sub in new[] { l.Description == l.ItemName ? null : l.Description, places.Count > 1 && l.Place is not null ? $"Giao tại: {l.Place}" : null }.Where(x => !string.IsNullOrWhiteSpace(x)))
            {
                var ds = r.Cells[1].AddParagraph(sub!);
                ds.Format.Font.Italic = true;
                ds.Format.Font.Size = 8;
            }
            r.Cells[2].AddParagraph(l.ItemCode);
            r.Cells[3].AddParagraph(l.Unit);
            r.Cells[4].AddParagraph(Qty(l.Quantity));
        }
        sec.AddParagraph("Phần nhà cung cấp điền").Format.Font.Bold = true;
        foreach (var label in new[] { "Loại tiền", "Ngày giao hàng", "Báo giá có hiệu lực đến", "Ghi chú" }) Field(sec, label, new string('.', 60));
        Signers(sec, width, d.Date, [("Nhà cung cấp", null), ("Người yêu cầu báo giá", d.Sender)]);
        return Pdf.Render(doc);
    }
}
