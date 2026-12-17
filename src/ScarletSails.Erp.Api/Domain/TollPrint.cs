using System.Globalization;
using MigraDoc.DocumentObjectModel;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

public sealed record TollStatementProduct(string Code, string Name, string Unit, decimal Ordered, decimal Completed, decimal Delivered);
/// <param name="Agreed">Cách xử lý phần dùng quá mức đã thống nhất.</param>
public sealed record TollStatementMaterial(string Code, string Name, string Unit, TollBalance Balance, string? Agreed);
/// <param name="Settled">false: bản đối chiếu tạm, đơn chưa quyết toán.</param>
public sealed record TollStatementDoc(PrintCompany Company, string No, DateTime Date, bool Settled, string Partner, string? ContractNo, List<TollStatementProduct> Products, List<TollStatementMaterial> Materials,
    List<(string Code, string Name, string Unit, decimal Qty)> Scrap, string? Note);
public sealed record TollSlipDoc(PrintCompany Company, string No, string Kind, DateTime Date, string OrderNo, string Partner, string? PartnerDoc, string? Person, string? Note,
    List<(string Code, string Name, string Unit, string Lot, string? Spec, decimal Qty)> Lines, string? Maker);

/// <summary>Bản in của nhận gia công (271): biên bản quyết toán vật tư với khách, phiếu giao nhận hàng của khách.</summary>
public static partial class VoucherPrint
{
    private static string Q0(decimal v) => v == 0 ? "" : Qty(v);

    public static byte[] TollStatement(TollStatementDoc d)
    {
        var doc = Pdf.NewDocument($"Quyết toán vật tư gia công {d.No}");
        const double width = 277;
        var sec = Page(doc, 297, 210);
        Header(sec, d.Company, width, null);
        TitleRow(sec, width, d.Settled ? "BIÊN BẢN QUYẾT TOÁN VẬT TƯ GIA CÔNG" : "BẢN ĐỐI CHIẾU VẬT TƯ GIA CÔNG", d.Date, [$"Đơn: {d.No}", .. d.ContractNo is null ? Array.Empty<string>() : [$"Hợp đồng: {d.ContractNo}"]]);
        Field(sec, "Bên giao gia công", d.Partner, bold: true);
        Field(sec, "Bên nhận gia công", d.Company.Name, bold: true);

        BlockTitle(sec, "Sản phẩm");
        var p = Grid(sec, [("STT", 12, ParagraphAlignment.Center), ("Mã", 35, ParagraphAlignment.Left), ("Sản phẩm", 110, ParagraphAlignment.Left), ("ĐVT", 18, ParagraphAlignment.Center), ("Theo đơn", 34, ParagraphAlignment.Right),
            ("Hoàn thành", 34, ParagraphAlignment.Right), ("Đã giao", 34, ParagraphAlignment.Right)]);
        foreach (var (x, n) in d.Products.Select((x, n) => (x, n + 1))) Row(p, [n.ToString(CultureInfo.InvariantCulture), x.Code, x.Name, x.Unit, Qty(x.Ordered), Q0(x.Completed), Q0(x.Delivered)]);

        BlockTitle(sec, "Vật tư bên giao gia công cung cấp");
        var t = Grid(sec, [("Mã", 25, ParagraphAlignment.Left), ("Vật tư", 48, ParagraphAlignment.Left), ("ĐVT", 13, ParagraphAlignment.Center), ("Đã nhận", 22, ParagraphAlignment.Right), ("Định mức", 22, ParagraphAlignment.Right),
            ("Được dùng", 22, ParagraphAlignment.Right), ("Đã dùng", 22, ParagraphAlignment.Right), ("Hỏng, mất", 20, ParagraphAlignment.Right), ("Trả lại", 20, ParagraphAlignment.Right), ("Chuyển đơn khác, được giữ", 26, ParagraphAlignment.Right),
            ("Còn lại", 18, ParagraphAlignment.Right), ("Vượt mức", 19, ParagraphAlignment.Right)]);
        foreach (var m in d.Materials)
        {
            var b = m.Balance;
            Row(t, [m.Code, m.Name, m.Unit, Q0(b.Use.Received), Q0(b.Norm), Q0(b.Allowed), Q0(b.Use.Used), Q0(b.Use.Lost), Q0(b.Use.Returned), Q0(b.Use.Carried + b.Use.Kept), Q0(b.Use.Remaining), Q0(b.Over)]);
        }
        var hint = sec.AddParagraph("Được dùng = định mức của sản phẩm hoàn thành cộng hao hụt cho phép. Vượt mức = đã dùng và hỏng mất trừ được dùng.");
        hint.Format.Font.Italic = true;
        hint.Format.Font.Size = 8;
        hint.Format.SpaceBefore = Unit.FromPoint(3);
        foreach (var m in d.Materials.Where(m => m.Agreed is not null)) Field(sec, $"Xử lý {m.Code} vượt {Qty(m.Balance.Over)} {m.Unit}", m.Agreed);
        if (d.Scrap.Count > 0) Field(sec, "Phế liệu đã trả", string.Join("; ", d.Scrap.Select(s => $"{s.Name} {Qty(s.Qty)} {s.Unit}")));
        if (!string.IsNullOrWhiteSpace(d.Note)) Field(sec, "Ghi chú", d.Note);
        Signers(sec, width, d.Date, [("ĐẠI DIỆN BÊN GIAO GIA CÔNG", null), ("THỦ KHO", null), ("ĐẠI DIỆN BÊN NHẬN GIA CÔNG", d.Company.Director)]);
        return Pdf.Render(doc);
    }

    public static byte[] TollSlip(TollSlipDoc d)
    {
        var doc = Pdf.NewDocument($"{d.Kind} {d.No}");
        const double width = 190;
        var sec = Page(doc, 210, 297);
        Header(sec, d.Company, width, null);
        TitleRow(sec, width, "PHIẾU GIAO NHẬN HÀNG GIA CÔNG", d.Date, [$"Số: {d.No}", $"Đơn: {d.OrderNo}"]);
        Field(sec, "Nội dung", d.Kind, bold: true);
        Field(sec, "Khách hàng", d.Partner, bold: true);
        if (d.PartnerDoc is not null) Field(sec, "Số phiếu của khách", d.PartnerDoc);
        if (d.Person is not null) Field(sec, "Người giao nhận", d.Person);
        if (d.Note is not null) Field(sec, "Diễn giải", d.Note);
        var t = Grid(sec, [("STT", 12, ParagraphAlignment.Center), ("Mã", 28, ParagraphAlignment.Left), ("Tên hàng", 60, ParagraphAlignment.Left), ("Quy cách, phẩm chất", 35, ParagraphAlignment.Left), ("Số lô", 20, ParagraphAlignment.Left),
            ("ĐVT", 13, ParagraphAlignment.Center), ("Số lượng", 22, ParagraphAlignment.Right)]);
        foreach (var (l, n) in d.Lines.Select((l, n) => (l, n + 1))) Row(t, [n.ToString(CultureInfo.InvariantCulture), l.Code, l.Name, l.Spec ?? "", l.Lot, l.Unit, Qty(l.Qty)]);
        var hint = sec.AddParagraph("Hàng thuộc sở hữu của khách hàng, giao nhận để gia công, không phải mua bán.");
        hint.Format.Font.Italic = true;
        hint.Format.Font.Size = 8;
        hint.Format.SpaceBefore = Unit.FromPoint(4);
        Signers(sec, width, d.Date, [("KHÁCH HÀNG", d.Person), ("THỦ KHO", null), ("NGƯỜI LẬP PHIẾU", d.Maker)]);
        return Pdf.Render(doc);
    }

    private static void Row(MigraDoc.DocumentObjectModel.Tables.Table t, string[] cells)
    {
        var r = t.AddRow();
        for (var i = 0; i < cells.Length; i++) r.Cells[i].AddParagraph(cells[i]);
    }
}
