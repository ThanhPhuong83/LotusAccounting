using System.Globalization;
using System.Xml.Linq;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Một hoá đơn trên thông báo sai sót. Nature: cancel (huỷ), adjust (điều chỉnh), replace (thay thế), explain (giải trình).</summary>
public sealed record ErrorNoticeLine(string TemplateCode, string Serial, int InvoiceNo, DateTime IssueDate, string? TaxAuthCode, string Nature, string Reason);

/// <summary>Thông báo hoá đơn điện tử có sai sót (mẫu 04/SS-HĐĐT). Kind 1: người bán tự phát hiện; 2: theo thông báo của cơ quan thuế.</summary>
public sealed record ErrorNoticeDoc(int Kind, DateTime NoticeDate, string? Place, string? TaxNoticeNo, DateTime? TaxNoticeDate,
    string? TaxOfficeCode, string? TaxOfficeName, string CompanyName, string? TaxCode, IReadOnlyList<ErrorNoticeLine> Lines);

/// <summary>
/// Kiểm tra và dựng XML thông báo 04/SS-HĐĐT (TBao / DLTBao / DSHDon). Phần ký số (DSCKS) do phần mềm ký / nhà cung cấp điền;
/// phải đối chiếu tài liệu kỹ thuật hiện hành của cơ quan thuế / nhà cung cấp trước khi nộp thật.
/// </summary>
public static class ErrorNoticeRules
{
    public const string FormCode = "04/SS-HĐĐT";
    public const string FormName = "Thông báo hóa đơn điện tử có sai sót";

    public static readonly IReadOnlyDictionary<string, (int Code, string Label)> Natures = new Dictionary<string, (int, string)>
    {
        ["cancel"] = (1, "Huỷ"), ["adjust"] = (2, "Điều chỉnh"), ["replace"] = (3, "Thay thế"), ["explain"] = (4, "Giải trình"),
    };

    public static List<string> Validate(ErrorNoticeDoc d)
    {
        var errs = new List<string>();
        if (d.Kind is not (1 or 2)) errs.Add("Loại thông báo phải là 1 (người bán tự phát hiện) hoặc 2 (theo thông báo của cơ quan thuế).");
        if (d.Kind == 2)
        {
            if (string.IsNullOrWhiteSpace(d.TaxNoticeNo)) errs.Add("Thông báo theo yêu cầu của cơ quan thuế: nhập số thông báo của cơ quan thuế.");
            if (d.TaxNoticeDate is null) errs.Add("Thông báo theo yêu cầu của cơ quan thuế: nhập ngày thông báo của cơ quan thuế.");
            else if (d.TaxNoticeDate.Value.Date > d.NoticeDate.Date) errs.Add("Ngày thông báo của cơ quan thuế không được sau ngày lập thông báo.");
        }
        if (string.IsNullOrWhiteSpace(d.TaxCode)) errs.Add("Đơn vị chưa có mã số thuế (Hệ thống › Đơn vị).");
        if (string.IsNullOrWhiteSpace(d.TaxOfficeName)) errs.Add("Chưa có cơ quan thuế quản lý (Thuế › Khai thuế › Thông tin cơ quan thuế).");
        if (d.Lines.Count == 0) errs.Add("Chọn ít nhất một hoá đơn có sai sót.");
        for (var i = 0; i < d.Lines.Count; i++)
        {
            var l = d.Lines[i];
            var n = $"Dòng {i + 1} (hoá đơn {l.TemplateCode}{l.Serial} số {l.InvoiceNo})";
            if (!Natures.ContainsKey(l.Nature)) errs.Add($"{n}: tính chất phải là huỷ, điều chỉnh, thay thế hoặc giải trình.");
            if (string.IsNullOrWhiteSpace(l.Reason) || l.Reason.Trim().Length < 5) errs.Add($"{n}: nhập lý do (tối thiểu 5 ký tự).");
            if (l.IssueDate.Date > d.NoticeDate.Date) errs.Add($"{n}: ngày lập hoá đơn sau ngày thông báo.");
        }
        if (d.Lines.GroupBy(l => (l.TemplateCode, l.Serial, l.InvoiceNo)).Any(g => g.Count() > 1)) errs.Add("Có hoá đơn trùng trên thông báo.");
        return errs;
    }

    private static string D(DateTime d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static XElement? Opt(string name, string? v) => string.IsNullOrWhiteSpace(v) ? null : new XElement(name, v.Trim());

    public static XDocument BuildXml(ErrorNoticeDoc d)
        => new(new XDeclaration("1.0", "UTF-8", null),
            new XElement("TBao",
                new XElement("DLTBao", new XAttribute("Id", "TBao"),
                    new XElement("PBan", EInvoiceRules.FormatVersion),
                    new XElement("MSo", FormCode),
                    new XElement("Ten", FormName),
                    new XElement("Loai", d.Kind),
                    d.Kind == 2 ? Opt("So", d.TaxNoticeNo) : null,
                    d.Kind == 2 && d.TaxNoticeDate is DateTime td ? new XElement("NTBCCQT", D(td)) : null,
                    Opt("MCQT", d.TaxOfficeCode),
                    Opt("TCQT", d.TaxOfficeName),
                    new XElement("TNNT", d.CompanyName.Trim()),
                    new XElement("MST", d.TaxCode?.Trim()),
                    Opt("DDanh", d.Place),
                    new XElement("NTBao", D(d.NoticeDate)),
                    new XElement("DSHDon", d.Lines.Select((l, i) => new XElement("HDon",
                        new XElement("STT", i + 1),
                        Opt("MCQTCap", l.TaxAuthCode),
                        new XElement("KHMSHDon", l.TemplateCode),
                        new XElement("KHHDon", l.Serial),
                        new XElement("SHDon", l.InvoiceNo),
                        new XElement("Ngay", D(l.IssueDate)),
                        new XElement("LADHDDT", 1),
                        new XElement("TCTBao", Natures.TryGetValue(l.Nature, out var nt) ? nt.Code : 0),
                        new XElement("LDo", l.Reason.Trim()))))),
                new XElement("DSCKS", new XElement("NNT"))));
}
