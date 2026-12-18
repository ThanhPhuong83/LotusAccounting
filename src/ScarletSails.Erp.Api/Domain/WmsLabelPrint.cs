using MigraDoc.DocumentObjectModel;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <param name="Image">Ảnh PNG: mã QR, hoặc mã vạch GS1-128 khi <paramref name="Linear"/>.</param>
/// <param name="Text">Nội dung mã in dưới ảnh (GS1 ở dạng "(AI)giá trị").</param>
public sealed record WmsLabel(string Code, string? Name, string Info, byte[] Image, bool Linear, string Text);

/// <summary>Đầu phiếu đóng gói / nhãn thùng (308): số phiếu soạn, nơi nhận, nguồn (đơn / lệnh), địa chỉ, ngày, chứng từ xuất.</summary>
public sealed record WmsPackingHead(string No, string Destination, string Source, string? Address, DateTime Date, string? VoucherNo);

/// <summary>Nhãn kho (307): vị trí (QR "LOC:mã"), mặt hàng (QR mã vạch hoặc "ITEM:mã"), lô (GS1-128 khi có GTIN, không thì QR "LOT:").
/// Khổ A4 hai cột, hoặc cuộn nhãn 100×50 mm mỗi nhãn một trang.</summary>
public static partial class VoucherPrint
{
    public static byte[] WmsLabels(List<WmsLabel> labels, bool roll)
    {
        var doc = Pdf.NewDocument("Nhãn kho");
        if (roll)
        {
            foreach (var k in labels)
            {
                var sec = doc.AddSection();
                sec.PageSetup = doc.DefaultPageSetup.Clone();
                sec.PageSetup.Orientation = Orientation.Portrait;
                sec.PageSetup.PageWidth = Unit.FromMillimeter(100);
                sec.PageSetup.PageHeight = Unit.FromMillimeter(50);
                sec.PageSetup.LeftMargin = sec.PageSetup.RightMargin = Unit.FromMillimeter(3);
                sec.PageSetup.TopMargin = sec.PageSetup.BottomMargin = Unit.FromMillimeter(3);
                var t = sec.AddTable();
                if (k.Linear)
                {
                    t.AddColumn(Unit.FromMillimeter(94));
                    var r = t.AddRow();
                    Info(r.Cells[0], k, 11);
                    LinearImage(r.Cells[0], k, 90);
                }
                else
                {
                    t.AddColumn(Unit.FromMillimeter(42));
                    t.AddColumn(Unit.FromMillimeter(52));
                    var r = t.AddRow();
                    var img = r.Cells[0].AddImage("base64:" + Convert.ToBase64String(k.Image));
                    img.Width = Unit.FromMillimeter(40);
                    img.LockAspectRatio = true;
                    Info(r.Cells[1], k, 14);
                }
            }
            return Pdf.Render(doc);
        }

        var a4 = Page(doc, 210, 297);
        var g = a4.AddTable();
        g.Borders.Width = 0.5;
        foreach (var w in new[] { 95d, 95d }) g.AddColumn(Unit.FromMillimeter(w));
        for (var i = 0; i < labels.Count; i += 2)
        {
            var r = g.AddRow();
            r.Height = Unit.FromMillimeter(45);
            for (var j = 0; j < 2 && i + j < labels.Count; j++)
            {
                var k = labels[i + j];
                var c = r.Cells[j];
                if (k.Linear)
                {
                    Info(c, k, 11);
                    LinearImage(c, k, 90);
                }
                else
                {
                    var inner = c.Elements.AddTable();
                    inner.AddColumn(Unit.FromMillimeter(36));
                    inner.AddColumn(Unit.FromMillimeter(57));
                    var ir = inner.AddRow();
                    var img = ir.Cells[0].AddImage("base64:" + Convert.ToBase64String(k.Image));
                    img.Width = Unit.FromMillimeter(34);
                    img.LockAspectRatio = true;
                    Info(ir.Cells[1], k, 14);
                }
            }
        }
        return Pdf.Render(doc);
    }

    /// <summary>Phiếu đóng gói (308): hàng trong từng thùng (mặt hàng, lô, số lượng), hàng đã soạn chưa đóng thùng.</summary>
    public static byte[] WmsPacking(PrintCompany company, WmsPackingHead h, int packages, List<(int Package, string Code, string Name, string Unit, string? Lot, decimal Qty)> packed,
        List<(string Code, string Name, string Unit, string? Lot, decimal Qty)> loose)
    {
        var doc = Pdf.NewDocument($"Phiếu đóng gói {h.No}");
        const double width = 190;
        var sec = Page(doc, 210, 297);
        Header(sec, company, width, null);
        TitleRow(sec, width, "PHIẾU ĐÓNG GÓI", h.Date, [$"Phiếu soạn: {h.No}", $"Số thùng: {packages}"]);
        Field(sec, "Nơi nhận", h.Destination, bold: true);
        if (h.Address is not null) Field(sec, "Địa chỉ", h.Address);
        Field(sec, "Theo", h.Source + (h.VoucherNo is null ? "" : $" — chứng từ {h.VoucherNo}"));
        sec.AddParagraph().Format.SpaceBefore = Unit.FromPoint(4);
        var t = Grid(sec, [("Thùng", 16, ParagraphAlignment.Center), ("Mã hàng", 30, ParagraphAlignment.Left), ("Tên hàng", 74, ParagraphAlignment.Left), ("ĐVT", 16, ParagraphAlignment.Center),
            ("Lô", 30, ParagraphAlignment.Left), ("Số lượng", 24, ParagraphAlignment.Right)]);
        foreach (var x in packed) Row(t, [$"{x.Package}/{packages}", x.Code, x.Name, x.Unit, x.Lot ?? "", Qty(x.Qty)]);
        foreach (var x in loose) Row(t, ["Chưa đóng", x.Code, x.Name, x.Unit, x.Lot ?? "", Qty(x.Qty)]);
        if (packed.Count == 0 && loose.Count == 0) Row(t, ["", "", "Chưa soạn được hàng nào", "", "", ""]);
        Signers(sec, width, h.Date, [("NGƯỜI NHẬN", null), ("NGƯỜI GIAO", null), ("THỦ KHO", null)]);
        return Pdf.Render(doc);
    }

    private static void Info(MigraDoc.DocumentObjectModel.Tables.Cell c, WmsLabel k, double size)
    {
        var h = c.AddParagraph(k.Code);
        h.Format.Font.Size = size;
        h.Format.Font.Bold = true;
        if (!string.IsNullOrWhiteSpace(k.Name)) c.AddParagraph(k.Name).Format.Font.Size = 9;
        c.AddParagraph(k.Info).Format.Font.Size = 8;
        if (!k.Linear) c.AddParagraph(k.Text).Format.Font.Size = 7;
    }

    private static void LinearImage(MigraDoc.DocumentObjectModel.Tables.Cell c, WmsLabel k, double widthMm)
    {
        var p = c.AddParagraph();
        p.Format.SpaceBefore = Unit.FromMillimeter(1);
        var img = p.AddImage("base64:" + Convert.ToBase64String(k.Image));
        img.Width = Unit.FromMillimeter(widthMm);
        img.Height = Unit.FromMillimeter(16);
        img.LockAspectRatio = false;
        var t = c.AddParagraph(k.Text);
        t.Format.Font.Size = 8;
        t.Format.Alignment = ParagraphAlignment.Center;
    }
}
