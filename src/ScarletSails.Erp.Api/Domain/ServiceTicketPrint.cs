using System.Globalization;
using MigraDoc.DocumentObjectModel;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Linh kiện đã xuất cho phiếu dịch vụ (phiếu xuất kho gắn phiếu).</summary>
public sealed record ServiceTicketPart(string ItemCode, string ItemName, string? Unit, decimal Quantity, string VoucherNo);

/// <summary>Phiếu dịch vụ để in (bảo hành / sửa chữa / bảo trì / lắp đặt) — khách ký nhận khi tiếp nhận và khi trả thiết bị.</summary>
public sealed record ServiceTicketDoc(PrintCompany Company, string No, string Kind, DateTime Received, string Priority, string Status,
    string? Customer, string? CustomerAddress, string? CustomerPhone, string? Contact,
    string? ItemCode, string? ItemName, string? SerialNo, string Coverage, DateTime? WarrantyUntil, string? ContractCode, string? ContractName, DateTime? PlannedDate,
    string Issue, string? Technician, DateTime? DueDate, string? Resolution, DateTime? ReturnedDate, decimal Labor, decimal Cost, string? Note,
    List<ServiceTicketPart> Parts, List<(string No, decimal Amount)> Invoices, string? Maker);

public static partial class VoucherPrint
{
    public static readonly Dictionary<string, string> ServiceKindTitles = new()
    {
        ["warranty"] = "PHIẾU BẢO HÀNH", ["repair"] = "PHIẾU SỬA CHỮA", ["maintenance"] = "PHIẾU BẢO TRÌ", ["install"] = "PHIẾU LẮP ĐẶT",
    };
    private static readonly Dictionary<string, string> ServicePriorities = new() { ["low"] = "Thấp", ["normal"] = "Bình thường", ["high"] = "Cao", ["urgent"] = "Khẩn" };
    private static readonly Dictionary<string, string> ServiceStatuses = new()
    {
        ["received"] = "Đã tiếp nhận", ["repairing"] = "Đang xử lý", ["done"] = "Đã xử lý xong", ["returned"] = "Đã trả khách", ["rejected"] = "Từ chối",
    };

    /// <summary>
    /// Phiếu dịch vụ khổ A4: khách hàng, thiết bị (serial, diện chi trả), yêu cầu, kỹ thuật viên / hạn xử lý, kết quả, linh kiện đã thay, tiền công / phí,
    /// chữ ký khách hàng — kỹ thuật viên — người lập phiếu.
    /// </summary>
    public static byte[] ServiceTicket(ServiceTicketDoc d)
    {
        var doc = Pdf.NewDocument($"{ServiceKindTitles.GetValueOrDefault(d.Kind, "PHIẾU DỊCH VỤ")} {d.No}");
        const double width = 190;
        var sec = Page(doc, 210, 297);
        Header(sec, d.Company, width, null);
        TitleRow(sec, width, ServiceKindTitles.GetValueOrDefault(d.Kind, "PHIẾU DỊCH VỤ"), d.Received,
            [$"Số: {d.No}", $"Ưu tiên: {ServicePriorities.GetValueOrDefault(d.Priority, d.Priority)}"]);
        static string Day(DateTime v) => v.ToString("dd'/'MM'/'yyyy", CultureInfo.InvariantCulture);
        const string dots = "..............................................................................................";

        BlockTitle(sec, "Khách hàng");
        Field(sec, "Khách hàng", d.Customer ?? dots, bold: d.Customer is not null);
        if (!string.IsNullOrWhiteSpace(d.CustomerAddress)) Field(sec, "Địa chỉ", d.CustomerAddress);
        if (!string.IsNullOrWhiteSpace(d.CustomerPhone)) Field(sec, "Điện thoại", d.CustomerPhone);
        if (!string.IsNullOrWhiteSpace(d.Contact)) Field(sec, "Người liên hệ", d.Contact);

        BlockTitle(sec, "Thiết bị");
        if (d.ItemCode is not null) Field(sec, "Thiết bị", $"{d.ItemCode} – {d.ItemName}");
        if (d.SerialNo is not null) Field(sec, "Số serial", d.SerialNo, bold: true);
        var cover = d.Coverage switch
        {
            "warranty" => "Còn bảo hành" + (d.WarrantyUntil is DateTime u ? $" (đến ngày {Day(u)})" : "") + " — không tính phí",
            "contract" => $"Theo hợp đồng dịch vụ {d.ContractCode}" + " — không tính phí",
            _ => "Tính phí" + (d.WarrantyUntil is DateTime e ? $" (hết bảo hành ngày {Day(e)})" : ""),
        };
        Field(sec, "Diện chi trả", cover, bold: true);
        if (d.ContractCode is not null && d.Coverage != "contract") Field(sec, "Hợp đồng dịch vụ", $"{d.ContractCode} – {d.ContractName}");
        if (d.PlannedDate is DateTime pd) Field(sec, "Kỳ bảo trì", Day(pd));

        BlockTitle(sec, "Tiếp nhận");
        Field(sec, "Tình trạng / yêu cầu của khách", d.Issue);
        Field(sec, "Kỹ thuật viên", d.Technician ?? dots);
        Field(sec, "Hạn xử lý", d.DueDate is DateTime dd ? Day(dd) : "....../....../..........");
        Field(sec, "Trạng thái", ServiceStatuses.GetValueOrDefault(d.Status, d.Status));

        BlockTitle(sec, "Kết quả xử lý");
        Field(sec, "Kết quả", string.IsNullOrWhiteSpace(d.Resolution) ? dots : d.Resolution);
        if (d.Parts.Count > 0)
        {
            var cap = sec.AddParagraph("Linh kiện đã thay / sử dụng:");
            cap.Format.SpaceBefore = Unit.FromPoint(4);
            cap.Format.SpaceAfter = Unit.FromPoint(2);
            var t = Grid(sec,
            [
                ("STT", 12, ParagraphAlignment.Center), ("Mã", 30, ParagraphAlignment.Left), ("Tên linh kiện", 82, ParagraphAlignment.Left),
                ("ĐVT", 18, ParagraphAlignment.Center), ("Số lượng", 22, ParagraphAlignment.Right), ("Phiếu xuất", 26, ParagraphAlignment.Center),
            ]);
            for (var k = 0; k < d.Parts.Count; k++)
            {
                var p = d.Parts[k];
                var r = t.AddRow();
                string[] cells = [(k + 1).ToString(CultureInfo.InvariantCulture), p.ItemCode, p.ItemName, p.Unit ?? "", Qty(p.Quantity), p.VoucherNo];
                for (var i = 0; i < cells.Length; i++) r.Cells[i].AddParagraph(cells[i]);
            }
        }
        if (d.Labor > 0) Field(sec, "Tiền công", $"{Pdf.Money(d.Labor)} đ");
        if (d.Cost > 0) Field(sec, "Chi phí khác", $"{Pdf.Money(d.Cost)} đ");
        foreach (var (no, amount) in d.Invoices) Field(sec, "Hoá đơn thu phí", $"{no} — {Pdf.Money(amount)} đ");
        Field(sec, "Ngày trả thiết bị", d.ReturnedDate is DateTime rd ? Day(rd) : "....../....../..........");
        if (!string.IsNullOrWhiteSpace(d.Note)) Field(sec, "Ghi chú", d.Note, italic: true);

        var hint = sec.AddParagraph("Khách hàng vui lòng mang theo phiếu này khi nhận lại thiết bị.");
        hint.Format.Font.Italic = true;
        hint.Format.Font.Size = 8;
        hint.Format.SpaceBefore = Unit.FromPoint(6);
        Signers(sec, width, d.ReturnedDate ?? d.Received, [("KHÁCH HÀNG", d.Customer), ("KỸ THUẬT VIÊN", d.Technician), ("NGƯỜI LẬP PHIẾU", d.Maker)]);
        return Pdf.Render(doc);
    }

    private static void BlockTitle(Section sec, string title)
    {
        var p = sec.AddParagraph(title.ToUpperInvariant());
        p.Format.Font.Bold = true;
        p.Format.SpaceBefore = Unit.FromPoint(8);
        p.Format.Borders.Bottom.Width = 0.5;
    }
}
