using System.Globalization;
using MigraDoc.DocumentObjectModel;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Một dòng của giấy bảo hành: mặt hàng (serial nếu có), thời hạn bảo hành tính từ ngày bán / giao.</summary>
public sealed record WarrantyCardLine(string ItemCode, string ItemName, string? Unit, string? SerialNo, decimal Quantity, int Months, DateTime SaleDate)
{
    /// <summary>Bảo hành đến hết ngày: ngày bán + số tháng − 1 ngày (như tra cứu serial).</summary>
    public DateTime Until => SaleDate.Date.AddMonths(Months).AddDays(-1);
}

/// <summary>Giấy bảo hành giao khách kèm hoá đơn bán / phiếu giao hàng (hàng có serial hoặc có thời hạn bảo hành).</summary>
public sealed record WarrantyCardDoc(PrintCompany Company, string VoucherNo, string VoucherLabel, DateTime Date, string? Customer, string? CustomerAddress,
    string? CustomerPhone, List<WarrantyCardLine> Lines, string? Maker);

public static partial class VoucherPrint
{
    /// <summary>Điều kiện bảo hành in sẵn trên giấy bảo hành.</summary>
    public static readonly string[] WarrantyTerms =
    [
        "Sản phẩm được bảo hành miễn phí theo thời hạn ghi trên giấy này đối với lỗi kỹ thuật của nhà sản xuất.",
        "Khi yêu cầu bảo hành, vui lòng mang theo giấy bảo hành (hoặc hoá đơn) và sản phẩm còn nguyên số serial, tem bảo hành.",
        "Không bảo hành khi số serial, tem bảo hành bị tẩy xoá, rách; sản phẩm hư hỏng do rơi vỡ, va đập, cháy nổ, nước, côn trùng, thiên tai, "
        + "sử dụng sai hướng dẫn hoặc tự ý sửa chữa.",
        "Thời gian bảo hành không kéo dài thêm khi sản phẩm được sửa chữa, thay thế linh kiện trong thời hạn bảo hành.",
    ];

    /// <summary>Giấy bảo hành khổ A4: khách hàng, chứng từ bán, bảng mặt hàng — serial — thời hạn — bảo hành đến, điều kiện bảo hành, chữ ký.</summary>
    public static byte[] WarrantyCard(WarrantyCardDoc d)
    {
        var doc = Pdf.NewDocument($"GIẤY BẢO HÀNH {d.VoucherNo}");
        const double width = 190;
        var sec = Page(doc, 210, 297);
        Header(sec, d.Company, width, null);
        TitleRow(sec, width, "GIẤY BẢO HÀNH", d.Date, [$"Số: {d.VoucherNo}"]);
        static string Day(DateTime v) => v.ToString("dd'/'MM'/'yyyy", CultureInfo.InvariantCulture);

        Field(sec, "Khách hàng", d.Customer ?? "..............................................................................", bold: d.Customer is not null);
        if (!string.IsNullOrWhiteSpace(d.CustomerAddress)) Field(sec, "Địa chỉ", d.CustomerAddress);
        if (!string.IsNullOrWhiteSpace(d.CustomerPhone)) Field(sec, "Điện thoại", d.CustomerPhone);
        Field(sec, "Kèm theo", $"{d.VoucherLabel} số {d.VoucherNo} ngày {Day(d.Date)}");

        var cap = sec.AddParagraph();
        cap.Format.SpaceBefore = Unit.FromPoint(6);
        cap.Format.SpaceAfter = Unit.FromPoint(2);
        var t = Grid(sec,
        [
            ("STT", 9, ParagraphAlignment.Center), ("Mã hàng", 24, ParagraphAlignment.Left), ("Tên hàng", 54, ParagraphAlignment.Left),
            ("Số serial", 34, ParagraphAlignment.Left), ("SL", 12, ParagraphAlignment.Right), ("Thời hạn", 19, ParagraphAlignment.Center),
            ("Ngày bán", 19, ParagraphAlignment.Center), ("Bảo hành đến", 19, ParagraphAlignment.Center),
        ]);
        for (var k = 0; k < d.Lines.Count; k++)
        {
            var l = d.Lines[k];
            var r = t.AddRow();
            string[] cells = [(k + 1).ToString(CultureInfo.InvariantCulture), l.ItemCode, l.ItemName, l.SerialNo ?? "", Qty(l.Quantity), $"{l.Months} tháng",
                Day(l.SaleDate), Day(l.Until)];
            for (var i = 0; i < cells.Length; i++) r.Cells[i].AddParagraph(cells[i]);
            r.Cells[7].Format.Font.Bold = true;
        }

        var head = sec.AddParagraph("ĐIỀU KIỆN BẢO HÀNH");
        head.Format.Font.Bold = true;
        head.Format.SpaceBefore = Unit.FromPoint(10);
        head.Format.SpaceAfter = Unit.FromPoint(2);
        for (var i = 0; i < WarrantyTerms.Length; i++)
        {
            var p = sec.AddParagraph($"{i + 1}. {WarrantyTerms[i]}");
            p.Format.Font.Size = 8.5;
            p.Format.SpaceAfter = Unit.FromPoint(1);
        }
        Signers(sec, width, d.Date, [("KHÁCH HÀNG", d.Customer), ("NGƯỜI BÁN HÀNG", d.Maker)]);
        return Pdf.Render(doc);
    }
}
