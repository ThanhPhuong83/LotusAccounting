using System.Runtime.CompilerServices;
using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

/// <summary>
/// Dựng một PDF (chữ thường, đậm, nghiêng) một lần khi nạp bộ test, trước khi các test chạy song song: lần chạy đầu sau khi build, các test PDF cùng nạp
/// font lần đầu đôi khi đo chữ sai (dòng xuống khác, cụm chữ bị tách — AdvanceTests.Settlement_pdf_shows_sections hỏng thất thường). Biện pháp giảm thiểu.
/// </summary>
internal static class PdfWarmUp
{
#pragma warning disable CA2255 // ModuleInitializer trong thư viện test là chủ ý.
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void Init()
    {
        var co = new PrintCompany("Công ty", "Hà Nội", "0100000000", "Giám đốc", "Kế toán trưởng", "Thủ quỹ");
        var d = new AdvanceSettlementDoc(co, "PK0001", new DateTime(2026, 1, 1), "NV", "Nhân viên", "Phòng", "141", "Khởi động font",
            [new("PC0001", new DateTime(2026, 1, 1), 1_000_000, false)], [new("Chi phí", "6427", 1_000_000)], null, "Kế toán");
        VoucherPrint.AdvanceSettlement(d);
    }
}
