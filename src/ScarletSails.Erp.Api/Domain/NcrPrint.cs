using System.Globalization;
using MigraDoc.DocumentObjectModel;
using ScarletSails.Erp.Api.Features;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Bản in phiếu không phù hợp (272).</summary>
public static partial class VoucherPrint
{
    public static byte[] Ncr(PrintCompany company, NcrEndpoints.PrintRow d, List<(string Kind, string Desc, string Who, DateTime Due, DateTime? Done, string? Result)> actions, List<(DateTime Date, bool Ok, string Note, string? By)> checks)
    {
        var doc = Pdf.NewDocument($"Phiếu không phù hợp {d.No}");
        const double width = 190;
        const string blank = "………………………………";
        var sec = Page(doc, 210, 297);
        string D(DateTime v) => v.ToString("dd'/'MM'/'yyyy", CultureInfo.InvariantCulture);
        string? Join(string? a, string? b) => string.IsNullOrEmpty(a) ? b : string.IsNullOrEmpty(b) ? a : $"{a}, {b}";
        Header(sec, company, width, null);
        TitleRow(sec, width, "PHIẾU XỬ LÝ SẢN PHẨM KHÔNG PHÙ HỢP", d.Date, [$"Số: {d.No}", $"Mức độ: {ProductionQuality.Severities[d.Severity]}"]);
        Field(sec, "Nội dung lỗi", d.Title, bold: true);
        Field(sec, "Phát hiện", Join(ProductionQuality.Sources[d.Source], d.Found));
        if (d.Item is not null) Field(sec, "Hàng", Join(Join(d.Item, d.Quantity is decimal q ? $"{Qty(q)} {d.Unit}" : null), d.Lot is null ? null : $"lô {d.Lot}"));
        if (d.Partner is not null) Field(sec, "Đối tượng", d.Partner);
        if (d.Reason is not null) Field(sec, "Loại lỗi", d.Reason);
        if (d.Description is not null) Field(sec, "Mô tả", d.Description);
        BlockTitle(sec, "1. Xử lý hàng không phù hợp");
        Field(sec, "Cách xử lý", d.Treatment is null ? blank : Join(ProductionQuality.Treatments[d.Treatment], d.TreatmentMore));
        BlockTitle(sec, "2. Nguyên nhân");
        Field(sec, "Nguyên nhân", d.RootCause ?? blank);
        BlockTitle(sec, "3. Việc khắc phục, phòng ngừa");
        if (actions.Count == 0) Field(sec, "Không cần khắc phục vì", d.NoAction ?? blank);
        else
        {
            var t = Grid(sec, [("Loại", 28, ParagraphAlignment.Left), ("Nội dung", 60, ParagraphAlignment.Left), ("Người làm", 28, ParagraphAlignment.Left), ("Hạn", 19, ParagraphAlignment.Center), ("Xong", 19, ParagraphAlignment.Center),
                ("Kết quả", 36, ParagraphAlignment.Left)]);
            foreach (var a in actions) Row(t, [ProductionQuality.ActionKinds[a.Kind], a.Desc, a.Who, D(a.Due), a.Done is DateTime x ? D(x) : "", a.Result ?? ""]);
        }
        BlockTitle(sec, "4. Kiểm lại hiệu lực");
        if (checks.Count == 0) Field(sec, "Kết quả", blank);
        foreach (var c in checks) Field(sec, D(c.Date), $"{(c.Ok ? "Có hiệu lực" : "Chưa hiệu lực")}. {c.Note}{(c.By is null ? "" : $" ({c.By})")}");
        Signers(sec, width, d.Date, [("NGƯỜI LẬP PHIẾU", d.Maker), ("NGƯỜI PHỤ TRÁCH", d.Owner), ("PHỤ TRÁCH CHẤT LƯỢNG", null)]);
        return Pdf.Render(doc);
    }
}
