using MigraDoc.DocumentObjectModel;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Số liệu chứng từ khấu trừ thuế TNCN của một nhân viên cho một khoảng tháng trong năm (tiền lương, tiền công).</summary>
public sealed record PitCertificateDoc(PrintCompany Company, string? CompanyPhone, string EmployeeCode, string EmployeeName, string? TaxCode, string? IdCardNo,
    string Residency, int Year, int FromMonth, int ToMonth, decimal Taxable, decimal Insurance, decimal Assessable, decimal Pit);

public static partial class VoucherPrint
{
    /// <summary>
    /// Bản in chứng từ khấu trừ thuế thu nhập cá nhân (tổ chức trả thu nhập cấp cho người lao động): thông tin tổ chức trả thu nhập, người nộp thuế,
    /// khoản thu nhập, thời điểm trả, thu nhập chịu thuế, thu nhập tính thuế, số thuế đã khấu trừ. Chứng từ điện tử (nếu dùng) lập qua phần mềm
    /// chứng từ điện tử đã đăng ký — bản này để ký, đóng dấu hoặc đối chiếu.
    /// </summary>
    public static byte[] PitCertificate(PitCertificateDoc d)
    {
        var doc = Pdf.NewDocument($"Chứng từ khấu trừ thuế TNCN {d.EmployeeCode} {d.Year}");
        const double width = 190;
        var sec = Page(doc, 210, 297);
        Header(sec, d.Company, width, null);

        var title = sec.AddParagraph("CHỨNG TỪ KHẤU TRỪ THUẾ THU NHẬP CÁ NHÂN");
        title.Format.Alignment = ParagraphAlignment.Center;
        title.Format.Font.Size = 14;
        title.Format.Font.Bold = true;
        title.Format.SpaceBefore = Unit.FromPoint(12);
        var sub = sec.AddParagraph("Ký hiệu: ............   Số: ............");
        sub.Format.Alignment = ParagraphAlignment.Center;
        sub.Format.SpaceAfter = Unit.FromPoint(8);

        SectionTitle(sec, "I. THÔNG TIN TỔ CHỨC, CÁ NHÂN TRẢ THU NHẬP");
        Field(sec, "[01] Tên tổ chức, cá nhân trả thu nhập", d.Company.Name, bold: true);
        Field(sec, "[02] Mã số thuế", d.Company.TaxCode);
        Field(sec, "[03] Địa chỉ", d.Company.Address);
        Field(sec, "[04] Điện thoại", d.CompanyPhone);

        SectionTitle(sec, "II. THÔNG TIN NGƯỜI NỘP THUẾ");
        Field(sec, "[05] Họ và tên", d.EmployeeName, bold: true);
        Field(sec, "[06] Mã số thuế", d.TaxCode);
        Field(sec, "[07] Số căn cước / CCCD", d.IdCardNo);
        Field(sec, "[08] Cá nhân cư trú / không cư trú", d.Residency == "nonresident" ? "Cá nhân không cư trú" : "Cá nhân cư trú");
        Field(sec, "Mã nhân viên", d.EmployeeCode);

        SectionTitle(sec, "III. THÔNG TIN THUẾ THU NHẬP CÁ NHÂN KHẤU TRỪ");
        Field(sec, "[09] Khoản thu nhập", "Tiền lương, tiền công");
        Field(sec, "[10] Khoản đóng bảo hiểm bắt buộc", Pdf.Money(d.Insurance) + " đồng");
        Field(sec, "[11] Thời điểm trả thu nhập", $"từ tháng {d.FromMonth:00} đến tháng {d.ToMonth:00} năm {d.Year}");
        Field(sec, "[12] Tổng thu nhập chịu thuế phải khấu trừ", Pdf.Money(d.Taxable) + " đồng", bold: true);
        Field(sec, "[13] Tổng thu nhập tính thuế", Pdf.Money(d.Assessable) + " đồng");
        Field(sec, "[14] Số thuế thu nhập cá nhân đã khấu trừ", Pdf.Money(d.Pit) + " đồng", bold: true);

        var note = sec.AddParagraph("Bản in từ sổ lương của đơn vị (số liệu theo bảng lương chi tiết nhân viên đã hạch toán).");
        note.Format.Font.Italic = true;
        note.Format.Font.Size = 8;
        note.Format.SpaceBefore = Unit.FromPoint(8);

        Signers(sec, width, DateTime.Today, [("NGƯỜI NHẬN", d.EmployeeName), ("ĐẠI DIỆN TỔ CHỨC TRẢ THU NHẬP", d.Company.Director)]);
        return Pdf.Render(doc);
    }

    private static void SectionTitle(Section sec, string text)
    {
        var p = sec.AddParagraph(text);
        p.Format.Font.Bold = true;
        p.Format.SpaceBefore = Unit.FromPoint(8);
        p.Format.SpaceAfter = Unit.FromPoint(2);
    }
}
