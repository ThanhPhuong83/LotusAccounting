using MigraDoc.DocumentObjectModel;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Một dòng bảng kê thu mua hàng hoá, dịch vụ mua vào không có hoá đơn (mẫu 01/TNDN).</summary>
public sealed record NoInvoiceLine(long VoucherId, string VoucherType, string VoucherNo, DateTime VoucherDate, string? Seller, string? Address, string? IdNo,
    string? Item, decimal? Quantity, decimal? UnitPrice, decimal Amount, string? Note);

public sealed record NoInvoiceDoc(PrintCompany Company, DateTime From, DateTime To, string? Place, string? Buyer, IReadOnlyList<NoInvoiceLine> Lines);

public static partial class VoucherPrint
{
    /// <summary>Bảng kê thu mua hàng hoá, dịch vụ mua vào không có hoá đơn — mẫu 01/TNDN, A4 ngang.</summary>
    public static byte[] NoInvoicePurchaseSheet(NoInvoiceDoc d)
    {
        var doc = Pdf.NewDocument("Bảng kê 01/TNDN");
        const double width = 277;
        var sec = Page(doc, 297, 210);
        Header(sec, d.Company, width, "01/TNDN");

        var title = sec.AddParagraph("BẢNG KÊ THU MUA HÀNG HOÁ, DỊCH VỤ MUA VÀO KHÔNG CÓ HOÁ ĐƠN");
        title.Format.Alignment = ParagraphAlignment.Center;
        title.Format.Font.Size = 14;
        title.Format.Font.Bold = true;
        title.Format.SpaceBefore = Unit.FromPoint(8);
        var sub = sec.AddParagraph($"Từ ngày {d.From:dd'/'MM'/'yyyy} đến ngày {d.To:dd'/'MM'/'yyyy}");
        sub.Format.Alignment = ParagraphAlignment.Center;
        sub.Format.Font.Italic = true;
        sub.Format.SpaceAfter = Unit.FromPoint(6);

        Field(sec, "Tên doanh nghiệp", d.Company.Name ?? "", bold: true);
        Field(sec, "Mã số thuế", d.Company.TaxCode ?? "");
        Field(sec, "Địa chỉ", d.Company.Address ?? "");
        Field(sec, "Địa chỉ nơi tổ chức thu mua", string.IsNullOrWhiteSpace(d.Place) ? d.Company.Address ?? "" : d.Place);
        Field(sec, "Người phụ trách thu mua", d.Buyer ?? "");
        sec.AddParagraph().Format.SpaceAfter = Unit.FromPoint(3);

        var t = Grid(sec,
        [
            ("STT", 10, ParagraphAlignment.Center), ("Ngày tháng năm mua hàng", 22, ParagraphAlignment.Center),
            ("Tên người bán", 42, ParagraphAlignment.Left), ("Địa chỉ người bán", 46, ParagraphAlignment.Left),
            ("Số CCCD / CMND", 24, ParagraphAlignment.Left), ("Tên mặt hàng", 44, ParagraphAlignment.Left),
            ("Số lượng", 18, ParagraphAlignment.Right), ("Đơn giá", 22, ParagraphAlignment.Right),
            ("Tổng giá thanh toán", 27, ParagraphAlignment.Right), ("Ghi chú", 22, ParagraphAlignment.Left),
        ]);
        var no = 0;
        foreach (var l in d.Lines)
        {
            var r = t.AddRow();
            r.Cells[0].AddParagraph((++no).ToString());
            r.Cells[1].AddParagraph($"{l.VoucherDate:dd'/'MM'/'yyyy}");
            r.Cells[2].AddParagraph(l.Seller ?? "");
            r.Cells[3].AddParagraph(l.Address ?? "");
            r.Cells[4].AddParagraph(l.IdNo ?? "");
            r.Cells[5].AddParagraph(l.Item ?? "");
            r.Cells[6].AddParagraph(l.Quantity is decimal q ? Pdf.Money(q, q == decimal.Truncate(q) ? 0 : 3) : "");
            r.Cells[7].AddParagraph(l.UnitPrice is decimal p ? Pdf.Money(p) : "");
            r.Cells[8].AddParagraph(Pdf.Money(l.Amount));
            r.Cells[9].AddParagraph(l.VoucherNo);
        }
        var tot = t.AddRow();
        tot.Format.Font.Bold = true;
        tot.Cells[0].MergeRight = 7;
        tot.Cells[0].AddParagraph("Tổng giá trị hàng hoá mua vào");
        tot.Cells[8].AddParagraph(Pdf.Money(d.Lines.Sum(x => x.Amount)));

        Signers(sec, width, DateTime.Today, [("NGƯỜI LẬP BẢNG KÊ", d.Buyer), ("GIÁM ĐỐC DOANH NGHIỆP", d.Company.Director)]);
        return Pdf.Render(doc);
    }
}
