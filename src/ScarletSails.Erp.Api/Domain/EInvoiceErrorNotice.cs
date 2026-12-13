using System.Globalization;
using System.Xml.Linq;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>
/// Một hoá đơn trên thông báo sai sót. Nature: mẫu từ 01/6/2025 — notify (thông báo), explain (giải trình); mẫu trước đó — cancel (huỷ),
/// adjust (điều chỉnh), replace (thay thế), explain (giải trình). <paramref name="InvoiceStatus"/>: trạng thái hoá đơn điện tử (kiểm tra thông báo).
/// </summary>
public sealed record ErrorNoticeLine(string TemplateCode, string Serial, int InvoiceNo, DateTime IssueDate, string? TaxAuthCode, string Nature, string Reason,
    string? InvoiceStatus = null);

/// <summary>Thông báo hoá đơn điện tử đã lập sai (mẫu 04/SS-HĐĐT). Kind 1: người bán tự phát hiện; 2: theo thông báo rà soát của cơ quan thuế (01/TB-RSĐT).</summary>
public sealed record ErrorNoticeDoc(int Kind, DateTime NoticeDate, string? Place, string? TaxNoticeNo, DateTime? TaxNoticeDate,
    string? TaxOfficeCode, string? TaxOfficeName, string CompanyName, string? TaxCode, IReadOnlyList<ErrorNoticeLine> Lines);

/// <summary>
/// Thông báo 04/SS-HĐĐT theo thời kỳ (ngày lập thông báo):
/// <list type="bullet">
/// <item>Từ 01/7/2026: Mẫu 04/SS-HĐĐT Phụ lục III Thông tư 91/2026/TT-BTC — Điều 10 khoản 1 điểm a (sai tên, địa chỉ, số tiền bằng chữ, nội dung khác
/// nhưng không sai mã số thuế, số tiền, thuế suất, tiền thuế, hàng hoá: thông báo, không lập lại hoá đơn), khoản 3 (cơ quan thuế thông báo rà soát
/// 01/TB-RSĐT → người bán giải trình / điều chỉnh, thay thế); không còn huỷ hoá đơn đã lập. Cột (8) "Thông báo/ Giải trình", (9) "Lý do/Thông báo của CQT".</item>
/// <item>Từ 01/6/2025 đến 30/6/2026: Mẫu 04/SS-HĐĐT Phụ lục IA Nghị định 70/2025/NĐ-CP — cùng 9 cột như trên.</item>
/// <item>Trước 01/6/2025: mẫu theo Thông tư 78/2021/TT-BTC (tính chất huỷ / điều chỉnh / thay thế / giải trình) — chỉ giữ để xem / tải thông báo cũ.</item>
/// </list>
/// XML mẫu mới: định dạng 2.1.1 — Quyết định 1233/QĐ-CT ngày 27/8/2026 của Cục Thuế (Phần II mục III khoản 1): Loai 1 = thông báo của NNT,
/// 2 = giải trình theo thông báo của CQT (cột 8 của mẫu); dòng: MCCQT, KHMSHDon, KHHDon, SHDon, Ngay, LADHDDT (Phụ lục VI), LDo.
/// Mẫu trước 01/6/2025: XML cũ (TCTBao) giữ để tải lại thông báo đã lập.
/// </summary>
public static class ErrorNoticeRules
{
    public const string FormCode = "04/SS-HĐĐT";
    public const string FormName = "Thông báo hóa đơn điện tử đã lập sai";
    public const string LegacyFormName = "Thông báo hóa đơn điện tử có sai sót";
    /// <summary>Ngày áp dụng mẫu 9 cột "Thông báo/ Giải trình" (NĐ 70/2025 có hiệu lực).</summary>
    public static readonly DateTime NewFormFrom = new(2025, 6, 1);
    /// <summary>Ngày Thông tư 91/2026/TT-BTC, Nghị định 254/2026/NĐ-CP có hiệu lực.</summary>
    public static readonly DateTime Tt91From = new(2026, 7, 1);

    public static bool IsLegacy(DateTime noticeDate) => noticeDate.Date < NewFormFrom;
    /// <summary>Phiên bản XML của thông báo theo mẫu cũ (đã dùng trước đây).</summary>
    public const string LegacyFormatVersion = "2.1.0";

    public static string LegalBasis(DateTime noticeDate) => noticeDate.Date >= Tt91From
        ? "Mẫu số 04/SS-HĐĐT Phụ lục III Thông tư 91/2026/TT-BTC"
        : noticeDate.Date >= NewFormFrom ? "Mẫu số 04/SS-HĐĐT Phụ lục IA Nghị định 70/2025/NĐ-CP" : "Mẫu số 04/SS-HĐĐT Thông tư 78/2021/TT-BTC";

    public static readonly IReadOnlyDictionary<string, (int Code, string Label)> Natures = new Dictionary<string, (int, string)>
    {
        ["cancel"] = (1, "Huỷ"), ["adjust"] = (2, "Điều chỉnh"), ["replace"] = (3, "Thay thế"), ["explain"] = (4, "Giải trình"),
    };

    /// <summary>Cột (8) mẫu từ 01/6/2025: người bán tự phát hiện → Thông báo; cơ quan thuế thông báo rà soát → Giải trình.</summary>
    public static readonly IReadOnlyDictionary<string, string> NewNatures = new Dictionary<string, string> { ["notify"] = "Thông báo", ["explain"] = "Giải trình" };

    /// <summary>Tính chất đúng của dòng theo loại thông báo (mẫu từ 01/6/2025).</summary>
    public static string NatureFor(int kind) => kind == 2 ? "explain" : "notify";

    public static string NatureLabel(string nature) => NewNatures.TryGetValue(nature, out var n) ? n : Natures.TryGetValue(nature, out var o) ? o.Label : nature;

    public static List<string> Validate(ErrorNoticeDoc d)
    {
        var errs = new List<string>();
        var legacy = IsLegacy(d.NoticeDate);
        if (d.Kind is not (1 or 2)) errs.Add("Loại thông báo phải là 1 (người bán tự phát hiện) hoặc 2 (theo thông báo rà soát của cơ quan thuế).");
        if (d.Kind == 2)
        {
            if (string.IsNullOrWhiteSpace(d.TaxNoticeNo)) errs.Add("Thông báo theo thông báo rà soát của cơ quan thuế: nhập số thông báo của cơ quan thuế.");
            if (d.TaxNoticeDate is null) errs.Add("Thông báo theo thông báo rà soát của cơ quan thuế: nhập ngày thông báo của cơ quan thuế.");
            else if (d.TaxNoticeDate.Value.Date > d.NoticeDate.Date) errs.Add("Ngày thông báo của cơ quan thuế không được sau ngày lập thông báo.");
        }
        if (string.IsNullOrWhiteSpace(d.TaxCode)) errs.Add("Đơn vị chưa có mã số thuế (Hệ thống › Đơn vị).");
        if (string.IsNullOrWhiteSpace(d.TaxOfficeName)) errs.Add("Chưa có cơ quan thuế quản lý (Thuế › Khai thuế › Thông tin cơ quan thuế).");
        if (!legacy)
        {
            // QĐ 1233/QĐ-CT: MCQT (mã cơ quan thuế quản lý) và DDanh (địa danh) bắt buộc.
            if (string.IsNullOrWhiteSpace(d.TaxOfficeCode)) errs.Add("Chưa có mã cơ quan thuế quản lý (Thuế › Khai thuế › Thông tin cơ quan thuế).");
            if (string.IsNullOrWhiteSpace(d.Place)) errs.Add("Nhập địa danh (nơi lập thông báo).");
        }
        if (d.Lines.Count == 0) errs.Add("Chọn ít nhất một hoá đơn đã lập sai.");
        for (var i = 0; i < d.Lines.Count; i++)
        {
            var l = d.Lines[i];
            var n = $"Dòng {i + 1} (hoá đơn {l.TemplateCode}{l.Serial} số {l.InvoiceNo})";
            if (legacy)
            {
                if (!Natures.ContainsKey(l.Nature)) errs.Add($"{n}: tính chất phải là huỷ, điều chỉnh, thay thế hoặc giải trình (mẫu trước 01/6/2025).");
            }
            else if (l.Nature != NatureFor(d.Kind))
                errs.Add(d.Kind == 2
                    ? $"{n}: thông báo theo thông báo rà soát của cơ quan thuế là giải trình."
                    : $"{n}: người bán tự phát hiện thì chỉ thông báo (sai tên, địa chỉ, số tiền bằng chữ… không sai mã số thuế, số tiền, thuế suất, tiền thuế, hàng hoá) — "
                      + "sai các nội dung đó thì lập hoá đơn điều chỉnh / thay thế, không còn huỷ hoá đơn.");
            // Thông báo (không lập lại hoá đơn) chỉ cho hoá đơn còn hiệu lực.
            if (!legacy && d.Kind == 1 && l.InvoiceStatus is "replaced" or "cancelled")
                errs.Add($"{n}: hoá đơn đã {(l.InvoiceStatus == "replaced" ? "bị thay thế" : "huỷ")} — không thông báo sai sót cho hoá đơn này.");
            if (string.IsNullOrWhiteSpace(l.Reason) || l.Reason.Trim().Length < 5) errs.Add($"{n}: nhập lý do (tối thiểu 5 ký tự).");
            else if (!legacy && ReasonColumn(d, l).Length > 255)
                errs.Add($"{n}: lý do{(d.Kind == 2 ? " (kèm số, ngày thông báo của cơ quan thuế)" : "")} tối đa 255 ký tự (QĐ 1233/QĐ-CT).");
            if (l.IssueDate.Date > d.NoticeDate.Date) errs.Add($"{n}: ngày lập hoá đơn sau ngày thông báo.");
        }
        if (d.Lines.GroupBy(l => (l.TemplateCode, l.Serial, l.InvoiceNo)).Any(g => g.Count() > 1)) errs.Add("Có hoá đơn trùng trên thông báo.");
        return errs;
    }

    /// <summary>Cột (9) "Lý do/Thông báo của CQT" của mẫu mới: lý do; giải trình theo thông báo rà soát thì kèm số / ngày thông báo của cơ quan thuế.</summary>
    public static string ReasonColumn(ErrorNoticeDoc d, ErrorNoticeLine l)
        => d.Kind == 2 && !string.IsNullOrWhiteSpace(d.TaxNoticeNo)
            ? $"{l.Reason.Trim()} (Thông báo của CQT số {d.TaxNoticeNo!.Trim()}{(d.TaxNoticeDate is DateTime t ? " ngày " + t.ToString("dd'/'MM'/'yyyy", CultureInfo.InvariantCulture) : "")})"
            : l.Reason.Trim();

    private static string D(DateTime d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static XElement? Opt(string name, string? v) => string.IsNullOrWhiteSpace(v) ? null : new XElement(name, v.Trim());

    /// <summary>XML thông báo: mẫu từ 01/6/2025 theo định dạng 2.1.1 (QĐ 1233/QĐ-CT); mẫu trước đó theo XML cũ.</summary>
    public static XDocument BuildXml(ErrorNoticeDoc d) => IsLegacy(d.NoticeDate) ? BuildLegacyXml(d) : new(new XDeclaration("1.0", "UTF-8", null),
        new XElement("TBao",
            new XElement("DLTBao", new XAttribute("Id", "TBao"),
                new XElement("PBan", EInvoiceRules.FormatVersion),
                new XElement("MSo", FormCode),
                new XElement("Ten", FormName),
                new XElement("Loai", d.Kind),
                Opt("MCQT", d.TaxOfficeCode),
                Opt("TCQT", d.TaxOfficeName),
                d.Kind == 2 ? Opt("So", d.TaxNoticeNo) : null,
                d.Kind == 2 && d.TaxNoticeDate is DateTime td ? new XElement("NTBCCQT", D(td)) : null,
                new XElement("MST", d.TaxCode?.Trim()),
                new XElement("TNNT", d.CompanyName.Trim()),
                Opt("DDanh", d.Place),
                new XElement("NTBao", D(d.NoticeDate)),
                new XElement("DSHDon", d.Lines.Select((l, i) => new XElement("HDon",
                    new XElement("STT", i + 1),
                    Opt("MCCQT", l.TaxAuthCode),
                    new XElement("KHMSHDon", l.TemplateCode),
                    new XElement("KHHDon", l.Serial),
                    new XElement("SHDon", l.InvoiceNo),
                    new XElement("Ngay", D(l.IssueDate)),
                    new XElement("LADHDDT", EInvoiceRules.LegalType(l.IssueDate)),
                    new XElement("LDo", Trunc(ReasonColumn(d, l), 255)))))),
            new XElement("DSCKS", new XElement("NNT"))));

    private static string Trunc(string s, int n) => s.Length <= n ? s : s[..n];

    /// <summary>XML thông báo theo mẫu trước 01/6/2025 (TCTBao: 1 huỷ, 2 điều chỉnh, 3 thay thế, 4 giải trình).</summary>
    private static XDocument BuildLegacyXml(ErrorNoticeDoc d) => new(new XDeclaration("1.0", "UTF-8", null),
            new XElement("TBao",
                new XElement("DLTBao", new XAttribute("Id", "TBao"),
                    new XElement("PBan", LegacyFormatVersion),
                    new XElement("MSo", FormCode),
                    new XElement("Ten", LegacyFormName),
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
