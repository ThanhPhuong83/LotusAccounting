using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Một chứng thư số khai trên tờ khai 01/ĐKTĐ-HĐĐT. Action: add (thêm mới), extend (gia hạn), stop (ngừng sử dụng).</summary>
public sealed record EInvoiceCertificate(string Issuer, string Serial, DateTime From, DateTime To, string Action = "add");

/// <summary>Tổ chức cung cấp dịch vụ hoá đơn điện tử / đơn vị truyền nhận khai trên tờ khai (mục 7, 8 mẫu 01/ĐKTĐ-HĐĐT TT 91/2026).</summary>
public sealed record EInvoiceServiceOrg(string Name, string TaxCode, DateTime From, DateTime? To = null, string? Note = null);

/// <summary>
/// Một dòng mục 6 "Đăng ký ủy nhiệm lập hóa đơn" (mẫu 01/ĐKTĐ-HĐĐT TT 91/2026; thẻ DKUNhiem QĐ 1233/QĐ-CT Phần II mục I.2):
/// loại hoá đơn, ký hiệu mẫu, ký hiệu hoá đơn ủy nhiệm; bên còn lại (bên nhận ủy nhiệm khi đơn vị ủy nhiệm, bên ủy nhiệm khi đơn vị nhận ủy nhiệm) —
/// tên + mã số thuế / số định danh cá nhân; mục đích; thời hạn; phương thức thanh toán hoá đơn ủy nhiệm.
/// </summary>
public sealed record EInvoiceDelegation(string InvoiceTypeName, string TemplateCode, string Serial, string PartyTaxCode, string PartyName,
    string Purpose, DateTime? From, DateTime? To, string PaymentMethod);

/// <summary>
/// Tờ khai đăng ký / thay đổi thông tin sử dụng hoá đơn điện tử (mẫu 01/ĐKTĐ-HĐĐT). Signer = người đại diện theo pháp luật (TNDDPLuat).
/// Các trường sau <see cref="Certificates"/> dùng cho mẫu Thông tư 91/2026/TT-BTC (từ 01/7/2026, XML 2.1.1 — QĐ 1233/QĐ-CT).
/// </summary>
public sealed record EInvoiceRegistrationDoc(
    string Kind, DateTime RegDate, string CompanyName, string? TaxCode, string? TaxOfficeCode, string? TaxOfficeName,
    string? ContactName, string? ContactAddress, string? ContactEmail, string? ContactPhone, string? Place, string? Signer,
    bool WithCode, bool WithoutCode, bool CashRegister, string? SendMethod, string? DataMode,
    IReadOnlyList<string> InvoiceTypes, IReadOnlyList<EInvoiceCertificate> Certificates,
    bool CashRegisterNoCode = false, bool HardArea = false, bool PublicAssetBody = false, bool ForeignPlatform = false,
    IReadOnlyList<string>? DataModes = null, string? RepPhone = null, string? RepIdNo = null, string? RepPassport = null,
    string RepNationalityCode = "VN", string RepNationality = "Việt Nam", DateTime? RepBirthDate = null,
    IReadOnlyList<EInvoiceServiceOrg>? Providers = null, IReadOnlyList<EInvoiceServiceOrg>? Transmitters = null,
    string? DelegationRole = null, IReadOnlyList<EInvoiceDelegation>? Delegations = null)
{
    /// <summary>Tờ khai ủy nhiệm / nhận ủy nhiệm lập hoá đơn (mục 6) — XML riêng QĐ 1233/QĐ-CT Phần II mục I.2.</summary>
    public bool IsDelegation => DelegationRole is not null;
    /// <summary>Phương thức chuyển dữ liệu đã chọn (mẫu mới chọn nhiều; tờ khai cũ một — <see cref="DataMode"/>).</summary>
    public IReadOnlyList<string> Modes => DataModes ?? (DataMode is null ? [] : [DataMode]);
    /// <summary>Có dùng hoá đơn không có mã của cơ quan thuế (kể cả khởi tạo từ máy tính tiền không mã).</summary>
    public bool AnyWithoutCode => WithoutCode || CashRegisterNoCode;
}

/// <summary>
/// Kiểm tra và dựng XML tờ khai 01/ĐKTĐ-HĐĐT. Bố cục theo định dạng dữ liệu trao đổi với cơ quan thuế (TKhai / DLTKhai / TTChung / NDTKhai);
/// phần ký số (DSCKS) do phần mềm ký / nhà cung cấp điền. Phải đối chiếu tài liệu kỹ thuật hiện hành của cơ quan thuế / nhà cung cấp trước khi nộp thật.
/// </summary>
public static class EInvoiceRegistrationRules
{
    public const string FormCode = "01/ĐKTĐ-HĐĐT";
    public const string FormName = "Tờ khai đăng ký/thay đổi thông tin sử dụng hóa đơn điện tử";

    /// <summary>Tờ khai từ ngày này theo mẫu Phụ lục III Thông tư 91/2026/TT-BTC (Nghị định 254/2026/NĐ-CP) + XML 2.1.1; trước đó mẫu / XML cũ.</summary>
    public static readonly DateTime Tt91From = new(2026, 7, 1);
    public static bool IsLegacy(DateTime regDate) => regDate.Date < Tt91From;

    /// <summary>
    /// Loại hoá đơn sử dụng → thẻ XML, theo thứ tự thẻ LHDSDung của QĐ 1233/QĐ-CT. Legacy = có trên tờ khai cũ (XML 2.1.0).
    /// </summary>
    public static readonly IReadOnlyDictionary<string, (string Tag, string Label, bool Legacy)> InvoiceTypes = new Dictionary<string, (string, string, bool)>
    {
        ["vat"] = ("HDGTGT", "Hoá đơn GTGT", true),
        ["vat_receipt"] = ("HDGTGTTHBLai", "Hoá đơn GTGT tích hợp biên lai thu thuế, phí, lệ phí", false),
        ["sales"] = ("HDBHang", "Hoá đơn bán hàng", true),
        ["sales_receipt"] = ("HDBHTHBLai", "Hoá đơn bán hàng tích hợp biên lai thu thuế, phí, lệ phí", false),
        ["commercial"] = ("HDTMai", "Hoá đơn thương mại", false),
        ["foreign_supplier"] = ("HDNCCNNgoai", "Hoá đơn nhà cung cấp ở nước ngoài không có cơ sở thường trú tại Việt Nam", false),
        ["public_asset"] = ("HDBTSCong", "Hoá đơn bán tài sản công", true),
        ["reserve"] = ("HDBHDTQGia", "Hoá đơn bán hàng dự trữ quốc gia", true),
        ["other"] = ("HDKhac", "Các loại hoá đơn khác", true),
        ["voucher"] = ("CTu", "Các chứng từ được in, phát hành, sử dụng và quản lý như hoá đơn", true),
    };

    /// <summary>Phương thức chuyển dữ liệu (thẻ PThuc QĐ 1233/QĐ-CT; mục 3 mẫu TT 91). Legacy = có trên tờ khai cũ.</summary>
    public static readonly IReadOnlyDictionary<string, (string Tag, string Label, bool Legacy)> DataModeTags = new Dictionary<string, (string, string, bool)>
    {
        ["full"] = ("CDDu", "Chuyển đầy đủ nội dung từng hoá đơn", true),
        ["revenue"] = ("CDLTHDThu", "Chuyển dữ liệu bảng tổng hợp doanh thu (Mẫu 01/TH-DT)", false),
        ["summary"] = ("CBTHop", "Chuyển theo Bảng tổng hợp dữ liệu hoá đơn điện tử (Mẫu 01/TH-HĐĐT)", true),
        ["transactions"] = ("CTTCTGDich", "Chuyển cơ sở dữ liệu thông tin chi tiết giao dịch (Mẫu 01/TTGD)", false),
    };

    public static readonly IReadOnlyDictionary<string, string> CertActions = new Dictionary<string, string>
    {
        ["add"] = "Thêm mới", ["extend"] = "Gia hạn", ["stop"] = "Ngừng sử dụng",
    };

    private static readonly Regex TaxCode = new(@"^\d{10}(-\d{3})?$|^\d{12}$", RegexOptions.Compiled);
    private static readonly Regex Email = new(@"^[^@\s]+@[^@\s]+\.[^@\s]+$", RegexOptions.Compiled);
    private static readonly Regex IdNo = new(@"^\d{12}$", RegexOptions.Compiled);
    private static readonly Regex Nation = new(@"^[A-Z]{2}$", RegexOptions.Compiled);

    private static void Len(List<string> errs, string? v, int max, string label)
    {
        if (v is not null && v.Trim().Length > max) errs.Add($"{label} tối đa {max} ký tự (QĐ 1233/QĐ-CT).");
    }

    /// <summary>Lỗi của tờ khai (rỗng = hợp lệ để gửi). Gom đủ lỗi để sửa một lần. Mẫu TT 91 (từ 01/7/2026): <see cref="ValidateTt91"/>.</summary>
    public static List<string> Validate(EInvoiceRegistrationDoc d)
        => d.IsDelegation ? ValidateDelegation(d) : IsLegacy(d.RegDate) ? ValidateLegacy(d) : ValidateTt91(d);

    /// <summary>
    /// Mẫu 01/ĐKTĐ-HĐĐT Phụ lục III TT 91/2026/TT-BTC + định dạng 2.1.1 (QĐ 1233/QĐ-CT Phần II mục I.1): bắt buộc tên CQT + mã CQT quản lý, người đại diện theo
    /// pháp luật (tên, điện thoại, CCCD 12 số với công dân Việt Nam / hộ chiếu, mã + tên quốc tịch — Phụ lục XIX, ngày sinh), địa chỉ liên hệ, thư điện tử, địa danh;
    /// người liên hệ / điện thoại liên hệ không bắt buộc.
    /// </summary>
    public static List<string> ValidateTt91(EInvoiceRegistrationDoc d)
    {
        var errs = new List<string>();
        if (d.Kind is not ("new" or "change")) errs.Add("Loại tờ khai phải là đăng ký mới hoặc thay đổi thông tin.");
        CheckHeaderTt91(errs, d);
        if (!d.WithCode && !d.CashRegister && !d.CashRegisterNoCode && !d.WithoutCode)
            errs.Add("Chọn ít nhất một hình thức hoá đơn (có mã, có mã từ máy tính tiền, không mã từ máy tính tiền, không mã).");
        if ((d.HardArea || d.PublicAssetBody) && !d.WithCode && !d.CashRegister)
            errs.Add("Mục 2a (địa bàn khó khăn / cơ quan xử lý tài sản công) chỉ áp dụng khi dùng hoá đơn có mã của cơ quan thuế.");
        if (d.AnyWithoutCode)
        {
            if (d.SendMethod is not ("direct" or "provider") && !d.ForeignPlatform)
                errs.Add("Hoá đơn không mã: chọn hình thức gửi dữ liệu (trực tiếp đến cơ quan thuế, qua tổ chức cung cấp dịch vụ, hoặc tổ chức nước ngoài qua nền tảng).");
            if (d.Modes.Count == 0) errs.Add("Hoá đơn không mã: chọn phương thức chuyển dữ liệu hoá đơn điện tử.");
        }
        foreach (var m in d.Modes.Where(m => !DataModeTags.ContainsKey(m))) errs.Add($"Phương thức chuyển dữ liệu \"{m}\" không hợp lệ.");
        if (d.InvoiceTypes.Count == 0) errs.Add("Chọn ít nhất một loại hoá đơn sử dụng.");
        foreach (var t in d.InvoiceTypes.Where(t => !InvoiceTypes.ContainsKey(t))) errs.Add($"Loại hoá đơn \"{t}\" không hợp lệ.");
        CheckCerts(errs, d);
        CheckOrgs(errs, d.Providers ?? [], "Tổ chức cung cấp dịch vụ");
        CheckOrgs(errs, d.Transmitters ?? [], "Đơn vị truyền nhận");
        return errs;
    }

    /// <summary>Thông tin chung (TTChung) mẫu TT 91 — chung cho tờ khai đăng ký / thay đổi (mục I.1) và tờ khai ủy nhiệm (mục I.2) QĐ 1233/QĐ-CT.</summary>
    private static void CheckHeaderTt91(List<string> errs, EInvoiceRegistrationDoc d)
    {
        if (string.IsNullOrWhiteSpace(d.TaxCode) || !TaxCode.IsMatch(d.TaxCode.Trim())) errs.Add("Mã số thuế của đơn vị chưa có hoặc không đúng dạng (Hệ thống › Đơn vị).");
        if (string.IsNullOrWhiteSpace(d.TaxOfficeName)) errs.Add("Chưa có cơ quan thuế quản lý (Thuế › Khai thuế › Thông tin cơ quan thuế).");
        if (string.IsNullOrWhiteSpace(d.TaxOfficeCode) || d.TaxOfficeCode.Trim().Length > 5) errs.Add("Chưa có mã cơ quan thuế quản lý (tối đa 5 ký tự — Thuế › Khai thuế › Thông tin cơ quan thuế).");
        Len(errs, d.TaxOfficeName, 100, "Tên cơ quan thuế quản lý");
        Len(errs, d.CompanyName, 400, "Tên người nộp thuế");
        if (string.IsNullOrWhiteSpace(d.Signer)) errs.Add("Chưa nhập người đại diện theo pháp luật.");
        Len(errs, d.Signer, 50, "Tên người đại diện theo pháp luật");
        if (string.IsNullOrWhiteSpace(d.RepPhone)) errs.Add("Chưa nhập điện thoại của người đại diện theo pháp luật.");
        Len(errs, d.RepPhone, 20, "Điện thoại người đại diện");
        var nation = (d.RepNationalityCode ?? "").Trim().ToUpperInvariant();
        if (!Nation.IsMatch(nation)) errs.Add("Mã quốc tịch người đại diện phải gồm 2 chữ cái (Phụ lục XIX QĐ 1233/QĐ-CT, VD: VN).");
        if (string.IsNullOrWhiteSpace(d.RepNationality)) errs.Add("Chưa nhập quốc tịch của người đại diện theo pháp luật.");
        Len(errs, d.RepNationality, 50, "Quốc tịch người đại diện");
        if (nation == "VN")
        {
            if (string.IsNullOrWhiteSpace(d.RepIdNo) || !IdNo.IsMatch(d.RepIdNo.Trim())) errs.Add("Công dân Việt Nam: nhập số định danh cá nhân (căn cước, 12 chữ số) của người đại diện.");
        }
        else if (string.IsNullOrWhiteSpace(d.RepPassport)) errs.Add("Người đại diện không mang quốc tịch Việt Nam: nhập số hộ chiếu.");
        Len(errs, d.RepPassport, 20, "Số hộ chiếu");
        if (d.RepBirthDate is not DateTime bd) errs.Add("Chưa nhập ngày sinh của người đại diện theo pháp luật.");
        else if (bd.Date >= d.RegDate.Date) errs.Add("Ngày sinh người đại diện phải trước ngày lập tờ khai.");
        if (string.IsNullOrWhiteSpace(d.ContactAddress)) errs.Add("Chưa nhập địa chỉ liên hệ.");
        Len(errs, d.ContactAddress, 400, "Địa chỉ liên hệ");
        if (string.IsNullOrWhiteSpace(d.ContactEmail) || !Email.IsMatch(d.ContactEmail.Trim())) errs.Add("Thư điện tử liên hệ chưa có hoặc không đúng dạng.");
        Len(errs, d.ContactEmail, 50, "Thư điện tử");
        Len(errs, d.ContactName, 50, "Người liên hệ");
        Len(errs, d.ContactPhone, 20, "Điện thoại liên hệ");
        if (string.IsNullOrWhiteSpace(d.Place)) errs.Add("Chưa nhập địa danh (nơi lập tờ khai).");
        Len(errs, d.Place, 50, "Địa danh");
    }

    /// <summary>Vai trò trên tờ khai ủy nhiệm (thẻ LDKUNhiem QĐ 1233/QĐ-CT: 1 = ủy nhiệm, 2 = nhận ủy nhiệm).</summary>
    public static readonly IReadOnlyDictionary<string, (int Code, string Label, string PartyLabel)> DelegationRoles = new Dictionary<string, (int, string, string)>
    {
        ["delegator"] = (1, "Ủy nhiệm lập hoá đơn", "Bên nhận ủy nhiệm"),
        ["receiver"] = (2, "Nhận ủy nhiệm lập hoá đơn", "Bên ủy nhiệm"),
    };

    /// <summary>Ký hiệu mẫu hoá đơn điện tử (khoản 1 Phụ lục I TT 91/2026/TT-BTC) → tên loại hoá đơn — gợi ý cột "Tên loại hóa đơn ủy nhiệm".</summary>
    public static readonly IReadOnlyDictionary<string, string> TemplateNames = new Dictionary<string, string>
    {
        ["1"] = "Hóa đơn giá trị gia tăng", ["2"] = "Hóa đơn bán hàng", ["3"] = "Hóa đơn bán tài sản công", ["4"] = "Hóa đơn bán hàng dự trữ quốc gia",
        ["5"] = "Các loại hóa đơn điện tử khác (tem, vé, thẻ, phiếu thu điện tử...)",
        ["6"] = "Chứng từ điện tử được sử dụng và quản lý như hóa đơn", ["7"] = "Hóa đơn thương mại điện tử",
        ["8"] = "Hóa đơn giá trị gia tăng tích hợp biên lai thu thuế, phí, lệ phí", ["9"] = "Hóa đơn bán hàng tích hợp biên lai thu thuế, phí, lệ phí",
    };

    /// <summary>Sáu ký tự ký hiệu hoá đơn (khoản 2 Phụ lục I TT 91/2026/TT-BTC): C/K, 2 số năm, chữ T/D/L/M/N/B/G/H/X/F, 2 chữ tự đặt.</summary>
    private static readonly Regex DelegationSerial = new(@"^[CK]\d{2}[TDLMNBGHXF][A-Z]{2}$", RegexOptions.Compiled);

    /// <summary>
    /// Tờ khai ủy nhiệm / nhận ủy nhiệm lập hoá đơn (khoản 3 Điều 9 TT 91/2026/TT-BTC; QĐ 1233/QĐ-CT Phần II mục I.2): là tờ khai thay đổi thông tin, chỉ theo mẫu
    /// TT 91 (từ 01/7/2026); thông tin chung như tờ khai đăng ký; mục 5 chứng thư số của cả hai bên (điểm b.1); mục 6 ít nhất một dòng, mọi cột bắt buộc theo QĐ 1233.
    /// </summary>
    public static List<string> ValidateDelegation(EInvoiceRegistrationDoc d)
    {
        var errs = new List<string>();
        if (!DelegationRoles.ContainsKey(d.DelegationRole ?? "")) errs.Add("Vai trò ủy nhiệm phải là ủy nhiệm hoặc nhận ủy nhiệm lập hoá đơn.");
        if (d.Kind != "change") errs.Add("Ủy nhiệm lập hoá đơn là thay đổi thông tin đăng ký sử dụng hoá đơn điện tử (điểm a khoản 3 Điều 9 TT 91/2026) — loại tờ khai phải là thay đổi thông tin.");
        if (IsLegacy(d.RegDate)) errs.Add("Tờ khai ủy nhiệm lập hoá đơn theo mẫu Thông tư 91/2026/TT-BTC — ngày lập từ 01/7/2026.");
        CheckHeaderTt91(errs, d);
        CheckCerts(errs, d);
        var rows = d.Delegations ?? [];
        if (rows.Count == 0) errs.Add("Mục 6: khai ít nhất một dòng đăng ký ủy nhiệm lập hoá đơn.");
        var party = DelegationRoles.TryGetValue(d.DelegationRole ?? "", out var role) ? role.PartyLabel.ToLowerInvariant() : "bên còn lại";
        var own = (d.TaxCode ?? "").Trim();
        for (var i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            var n = $"Mục 6 dòng {i + 1}";
            if (string.IsNullOrWhiteSpace(r.InvoiceTypeName)) errs.Add($"{n}: chưa nhập tên loại hoá đơn ủy nhiệm.");
            Len(errs, r.InvoiceTypeName, 100, n + ": tên loại hoá đơn");
            if (!TemplateNames.ContainsKey((r.TemplateCode ?? "").Trim())) errs.Add($"{n}: ký hiệu mẫu hoá đơn là một chữ số 1–9 (Phụ lục I TT 91/2026/TT-BTC).");
            if (!DelegationSerial.IsMatch((r.Serial ?? "").Trim())) errs.Add($"{n}: ký hiệu hoá đơn ủy nhiệm gồm 6 ký tự (VD: C26TAA — C/K, 2 số năm, chữ T/D/L/M/N/B/G/H/X/F, 2 chữ in hoa).");
            if (string.IsNullOrWhiteSpace(r.PartyTaxCode) || !TaxCode.IsMatch(r.PartyTaxCode.Trim())) errs.Add($"{n}: mã số thuế / số định danh cá nhân của {party} chưa có hoặc không đúng dạng.");
            else if (r.PartyTaxCode.Trim() == own) errs.Add($"{n}: {party} không được là chính đơn vị lập tờ khai.");
            if (string.IsNullOrWhiteSpace(r.PartyName)) errs.Add($"{n}: chưa nhập tên {party}.");
            Len(errs, r.PartyName, 400, n + ": tên " + party);
            if (string.IsNullOrWhiteSpace(r.Purpose)) errs.Add($"{n}: chưa nhập mục đích ủy nhiệm.");
            Len(errs, r.Purpose, 255, n + ": mục đích ủy nhiệm");
            if (r.From is null || r.To is null) errs.Add($"{n}: nhập đủ thời hạn ủy nhiệm (từ ngày, đến ngày).");
            else if (r.To.Value.Date < r.From.Value.Date) errs.Add($"{n}: thời hạn ủy nhiệm đến ngày trước từ ngày.");
            if (string.IsNullOrWhiteSpace(r.PaymentMethod)) errs.Add($"{n}: chưa nhập phương thức thanh toán hoá đơn ủy nhiệm (trách nhiệm thanh toán tiền hàng — điểm a khoản 2 Điều 9 TT 91/2026).");
            Len(errs, r.PaymentMethod, 50, n + ": phương thức thanh toán");
        }
        var dup = rows.GroupBy(r => ((r.TemplateCode ?? "").Trim(), (r.Serial ?? "").Trim().ToUpperInvariant(), (r.PartyTaxCode ?? "").Trim())).FirstOrDefault(g => g.Count() > 1);
        if (dup is not null) errs.Add($"Mục 6: trùng dòng ký hiệu {dup.Key.Item1}{dup.Key.Item2} với mã số thuế {dup.Key.Item3}.");
        return errs;
    }

    private static void CheckOrgs(List<string> errs, IReadOnlyList<EInvoiceServiceOrg> orgs, string what)
    {
        for (var i = 0; i < orgs.Count; i++)
        {
            var o = orgs[i];
            var n = $"{what} dòng {i + 1}";
            if (string.IsNullOrWhiteSpace(o.Name)) errs.Add($"{n}: chưa nhập tên.");
            Len(errs, o.Name, 400, n + ": tên");
            if (string.IsNullOrWhiteSpace(o.TaxCode) || !TaxCode.IsMatch(o.TaxCode.Trim())) errs.Add($"{n}: mã số thuế chưa có hoặc không đúng dạng.");
            if (o.To is DateTime to && to.Date < o.From.Date) errs.Add($"{n}: đến ngày trước từ ngày.");
            Len(errs, o.Note, 255, n + ": ghi chú");
        }
    }

    private static void CheckCerts(List<string> errs, EInvoiceRegistrationDoc d)
    {
        if (d.Certificates.Count == 0) errs.Add("Khai ít nhất một chứng thư số dùng để ký hoá đơn.");
        for (var i = 0; i < d.Certificates.Count; i++)
        {
            var c = d.Certificates[i];
            var n = $"Chứng thư số dòng {i + 1}";
            if (string.IsNullOrWhiteSpace(c.Issuer)) errs.Add($"{n}: chưa nhập tổ chức cung cấp chứng thư.");
            if (string.IsNullOrWhiteSpace(c.Serial)) errs.Add($"{n}: chưa nhập số sê-ri.");
            else if (c.Serial.Trim().Length > 40) errs.Add($"{n}: số sê-ri tối đa 40 ký tự.");
            if (c.To < c.From) errs.Add($"{n}: ngày hết hạn trước ngày bắt đầu.");
            if (!CertActions.ContainsKey(c.Action)) errs.Add($"{n}: hình thức đăng ký phải là thêm mới, gia hạn hoặc ngừng sử dụng.");
            else if (c.Action != "stop" && c.To.Date < d.RegDate.Date) errs.Add($"{n}: chứng thư đã hết hạn — gia hạn chứng thư hoặc khai ngừng sử dụng.");
        }
        if (d.Certificates.GroupBy(c => c.Serial.Trim().ToUpperInvariant()).Any(g => g.Count() > 1)) errs.Add("Có chứng thư số khai trùng số sê-ri.");
    }

    /// <summary>Tờ khai lập trước 01/7/2026 (mẫu cũ, XML 2.1.0) — giữ kiểm tra như khi lập.</summary>
    public static List<string> ValidateLegacy(EInvoiceRegistrationDoc d)
    {
        var errs = new List<string>();
        if (d.Kind is not ("new" or "change")) errs.Add("Loại tờ khai phải là đăng ký mới hoặc thay đổi thông tin.");
        if (string.IsNullOrWhiteSpace(d.TaxCode) || !TaxCode.IsMatch(d.TaxCode.Trim())) errs.Add("Mã số thuế của đơn vị chưa có hoặc không đúng dạng (Hệ thống › Đơn vị).");
        if (string.IsNullOrWhiteSpace(d.TaxOfficeName)) errs.Add("Chưa có cơ quan thuế quản lý (Thuế › Khai thuế › Thông tin cơ quan thuế).");
        if (string.IsNullOrWhiteSpace(d.ContactName)) errs.Add("Chưa nhập người liên hệ.");
        if (string.IsNullOrWhiteSpace(d.ContactAddress)) errs.Add("Chưa nhập địa chỉ liên hệ.");
        if (string.IsNullOrWhiteSpace(d.ContactEmail) || !Email.IsMatch(d.ContactEmail.Trim())) errs.Add("Thư điện tử liên hệ chưa có hoặc không đúng dạng.");
        if (string.IsNullOrWhiteSpace(d.ContactPhone)) errs.Add("Chưa nhập điện thoại liên hệ.");
        if (string.IsNullOrWhiteSpace(d.Signer)) errs.Add("Chưa nhập người ký tờ khai (người đại diện theo pháp luật).");
        if (!d.WithCode && !d.WithoutCode && !d.CashRegister) errs.Add("Chọn ít nhất một hình thức hoá đơn (có mã, không mã, có mã từ máy tính tiền).");
        if (d.WithoutCode)
        {
            if (d.SendMethod is not ("direct" or "provider")) errs.Add("Hoá đơn không mã: chọn cách gửi dữ liệu (trực tiếp đến cơ quan thuế hoặc qua tổ chức cung cấp dịch vụ).");
            if (d.Modes.Count != 1 || d.Modes[0] is not ("full" or "summary")) errs.Add("Hoá đơn không mã: chọn phương thức chuyển dữ liệu (đầy đủ từng hoá đơn hoặc bảng tổng hợp).");
        }
        if (d.InvoiceTypes.Count == 0) errs.Add("Chọn ít nhất một loại hoá đơn sử dụng.");
        foreach (var t in d.InvoiceTypes.Where(t => !InvoiceTypes.TryGetValue(t, out var x) || !x.Legacy)) errs.Add($"Loại hoá đơn \"{t}\" không có trên mẫu cũ (trước 01/7/2026).");
        CheckCerts(errs, d);
        return errs;
    }

    /// <summary>
    /// Cảnh báo lệch giữa tờ khai đã được chấp nhận và ký hiệu đang dùng: ký hiệu C (có mã) / K (không mã) phải thuộc hình thức đã đăng ký;
    /// loại hoá đơn (mẫu 1 GTGT / 2 bán hàng) phải đã đăng ký.
    /// </summary>
    public static List<string> SeriesWarnings(EInvoiceRegistrationDoc? accepted, IEnumerable<(string Template, string Serial)> activeSeries)
    {
        var warns = new List<string>();
        var series = activeSeries.ToList();
        if (accepted is null)
        {
            if (series.Count > 0) warns.Add("Chưa có tờ khai 01/ĐKTĐ-HĐĐT được cơ quan thuế chấp nhận — chỉ dùng hoá đơn điện tử sau khi được chấp nhận.");
            return warns;
        }
        foreach (var (t, s) in series)
        {
            if (s.StartsWith('C') && !accepted.WithCode && !accepted.CashRegister) warns.Add($"Ký hiệu {t}{s} là hoá đơn có mã nhưng tờ khai đã chấp nhận không đăng ký hình thức có mã.");
            if (s.StartsWith('K') && !accepted.AnyWithoutCode) warns.Add($"Ký hiệu {t}{s} là hoá đơn không mã nhưng tờ khai đã chấp nhận không đăng ký hình thức không mã.");
            var type = t switch { "1" => "vat", "6" => "voucher", _ => "sales" };
            if (!accepted.InvoiceTypes.Contains(type)) warns.Add($"Ký hiệu {t}{s} là {InvoiceTypes[type].Label.ToLowerInvariant()} nhưng tờ khai chưa đăng ký loại hoá đơn này.");
        }
        return warns;
    }

    /// <summary>Phiên bản thông điệp tờ khai mẫu TT 91 (QĐ 1233/QĐ-CT); tờ khai lập trước 01/7/2026 giữ <see cref="LegacyFormatVersion"/>.</summary>
    public const string FormatVersion = "2.1.1";
    public const string LegacyFormatVersion = "2.1.0";

    private static string D(DateTime d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    /// <summary>Kiểu ngày giờ QĐ 1233/QĐ-CT: YYYY-MM-DDThh:mm:ss (giờ Việt Nam).</summary>
    private static string Dt(DateTime d) => d.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);
    private static string? T(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();

    /// <summary>XML theo ngày lập: từ 01/7/2026 định dạng 2.1.1 (mẫu TT 91), trước đó định dạng cũ.</summary>
    public static XDocument BuildXml(EInvoiceRegistrationDoc d)
        => d.IsDelegation ? BuildDelegationXml(d) : IsLegacy(d.RegDate) ? BuildLegacyXml(d) : BuildXml211(d);

    /// <summary>
    /// QĐ 1233/QĐ-CT Phần II mục I.2 — tờ khai đăng ký thay đổi thông tin khi ủy nhiệm / nhận ủy nhiệm lập hoá đơn (thông điệp loại 9). Thứ tự thẻ TTChung: PBan, MSo, Ten,
    /// LDKUNhiem, TNNT, MST, CQTQLy, MCQTQLy, TNDDPLuat, DTDDPLuat, CCCDan, SHChieu, MQTNDDPLuat, QTDDPLuat, NSDDPLuat, DCLHe, DCTDTu, NLHe, DTLHe, DDanh, NLap;
    /// NDTKhai: DSCTSSDung (CTS), DSDKUNhiem (DKUNhiem: STT, TLHDon, KHMSHDon, KHHDon, MST, TTChuc, MDich, TNgay, DNgay, PThuc).
    /// </summary>
    public static XDocument BuildDelegationXml(EInvoiceRegistrationDoc d)
    {
        var vn = (d.RepNationalityCode ?? "").Trim().ToUpperInvariant() == "VN";
        var tt = new XElement("TTChung",
            new XElement("PBan", FormatVersion),
            new XElement("MSo", FormCode),
            new XElement("Ten", FormName),
            new XElement("LDKUNhiem", DelegationRoles.TryGetValue(d.DelegationRole ?? "", out var role) ? role.Code : 0),
            new XElement("TNNT", d.CompanyName.Trim()),
            new XElement("MST", T(d.TaxCode)),
            new XElement("CQTQLy", T(d.TaxOfficeName)),
            new XElement("MCQTQLy", T(d.TaxOfficeCode)),
            new XElement("TNDDPLuat", T(d.Signer)),
            new XElement("DTDDPLuat", T(d.RepPhone)),
            vn ? new XElement("CCCDan", T(d.RepIdNo)) : Opt("CCCDan", d.RepIdNo),
            Opt("SHChieu", d.RepPassport),
            new XElement("MQTNDDPLuat", (d.RepNationalityCode ?? "").Trim().ToUpperInvariant()),
            new XElement("QTDDPLuat", T(d.RepNationality)),
            new XElement("NSDDPLuat", d.RepBirthDate is DateTime b ? D(b) : null),
            new XElement("DCLHe", T(d.ContactAddress)),
            new XElement("DCTDTu", T(d.ContactEmail)),
            Opt("NLHe", d.ContactName),
            Opt("DTLHe", d.ContactPhone),
            new XElement("DDanh", T(d.Place)),
            new XElement("NLap", D(d.RegDate)));
        var nd = new XElement("NDTKhai",
            new XElement("DSCTSSDung", d.Certificates.Select((c, i) => new XElement("CTS",
                new XElement("STT", i + 1),
                new XElement("TTChuc", c.Issuer.Trim()),
                new XElement("Seri", c.Serial.Trim()),
                new XElement("TNgay", Dt(c.From)),
                new XElement("DNgay", Dt(c.To)),
                new XElement("HThuc", c.Action switch { "add" => 1, "extend" => 2, _ => 3 })))),
            new XElement("DSDKUNhiem", (d.Delegations ?? []).Select((r, i) => new XElement("DKUNhiem",
                new XElement("STT", i + 1),
                new XElement("TLHDon", r.InvoiceTypeName.Trim()),
                new XElement("KHMSHDon", r.TemplateCode.Trim()),
                new XElement("KHHDon", r.Serial.Trim().ToUpperInvariant()),
                new XElement("MST", r.PartyTaxCode.Trim()),
                new XElement("TTChuc", r.PartyName.Trim()),
                new XElement("MDich", r.Purpose.Trim()),
                new XElement("TNgay", r.From is DateTime f ? D(f) : null),
                new XElement("DNgay", r.To is DateTime t ? D(t) : null),
                new XElement("PThuc", r.PaymentMethod.Trim())))));
        return new XDocument(new XDeclaration("1.0", "UTF-8", null),
            new XElement("TKhai",
                new XElement("DLTKhai", new XAttribute("Id", "TKhai"), tt, nd),
                new XElement("DSCKS", new XElement("NNT"))));
    }

    /// <summary>
    /// QĐ 1233/QĐ-CT Phần II mục I.1 — thứ tự thẻ TTChung: PBan, MSo, Ten, HThuc, TNNT, MST, CQTQLy, MCQTQLy, TNDDPLuat, DTDDPLuat, CCCDan, SHChieu,
    /// MQTNDDPLuat, QTDDPLuat, NSDDPLuat, DCLHe, DCTDTu, NLHe, DTLHe, DDanh, NLap; NDTKhai: HTHDon, HTGDLHDDT, PThuc, LHDSDung, DSCTSSDung, TTTCGP, TTTCTN.
    /// Chưa khai: đơn vị hạch toán phụ thuộc / ủy quyền tra cứu, tạm ngừng sử dụng, tích hợp chứng từ (cụm không bắt buộc). Ủy nhiệm lập hoá đơn: tờ khai riêng — <see cref="BuildDelegationXml"/>.
    /// </summary>
    public static XDocument BuildXml211(EInvoiceRegistrationDoc d)
    {
        var vn = (d.RepNationalityCode ?? "").Trim().ToUpperInvariant() == "VN";
        var tt = new XElement("TTChung",
            new XElement("PBan", FormatVersion),
            new XElement("MSo", FormCode),
            new XElement("Ten", FormName),
            new XElement("HThuc", d.Kind == "new" ? 1 : 2),
            new XElement("TNNT", d.CompanyName.Trim()),
            new XElement("MST", T(d.TaxCode)),
            new XElement("CQTQLy", T(d.TaxOfficeName)),
            new XElement("MCQTQLy", T(d.TaxOfficeCode)),
            new XElement("TNDDPLuat", T(d.Signer)),
            new XElement("DTDDPLuat", T(d.RepPhone)),
            vn ? new XElement("CCCDan", T(d.RepIdNo)) : Opt("CCCDan", d.RepIdNo),
            Opt("SHChieu", d.RepPassport),
            new XElement("MQTNDDPLuat", (d.RepNationalityCode ?? "").Trim().ToUpperInvariant()),
            new XElement("QTDDPLuat", T(d.RepNationality)),
            new XElement("NSDDPLuat", d.RepBirthDate is DateTime b ? D(b) : null),
            new XElement("DCLHe", T(d.ContactAddress)),
            new XElement("DCTDTu", T(d.ContactEmail)),
            Opt("NLHe", d.ContactName),
            Opt("DTLHe", d.ContactPhone),
            new XElement("DDanh", T(d.Place)),
            new XElement("NLap", D(d.RegDate)));
        var nc = d.AnyWithoutCode;
        static XElement Org(string tag, string nameTag, string taxTag, EInvoiceServiceOrg o, int i) => new(tag,
            new XElement("STT", i + 1),
            new XElement(nameTag, o.Name.Trim()),
            new XElement(taxTag, o.TaxCode.Trim()),
            new XElement("TNgay", D(o.From)),
            o.To is DateTime to ? new XElement("DNgay", D(to)) : null,
            Opt("GChu", o.Note));
        var providers = d.Providers ?? [];
        var transmitters = d.Transmitters ?? [];
        var nd = new XElement("NDTKhai",
            new XElement("HTHDon", Flag("CMa", d.WithCode), Flag("CMTMTTien", d.CashRegister), Flag("KCMTMTTien", d.CashRegisterNoCode), Flag("KCMa", d.WithoutCode)),
            new XElement("HTGDLHDDT",
                Flag("NNTDBKKhan", d.HardArea),
                Flag("CQXLTSCong", d.PublicAssetBody),
                Flag("CDLTTDCQT", nc && d.SendMethod == "direct"),
                Flag("CDLQTCTN", nc && d.SendMethod == "provider"),
                Flag("TCNNgoai", nc && d.ForeignPlatform)),
            new XElement("PThuc", DataModeTags.Select(kv => Flag(kv.Value.Tag, nc && d.Modes.Contains(kv.Key)))),
            new XElement("LHDSDung", InvoiceTypes.Select(kv => Flag(kv.Value.Tag, d.InvoiceTypes.Contains(kv.Key)))),
            new XElement("DSCTSSDung", d.Certificates.Select((c, i) => new XElement("CTS",
                new XElement("STT", i + 1),
                new XElement("TTChuc", c.Issuer.Trim()),
                new XElement("Seri", c.Serial.Trim()),
                new XElement("TNgay", Dt(c.From)),
                new XElement("DNgay", Dt(c.To)),
                new XElement("HThuc", c.Action switch { "add" => 1, "extend" => 2, _ => 3 })))),
            providers.Count == 0 ? null : new XElement("TTTCGP", providers.Select((o, i) => Org("TCGP", "TTCGP", "MSTTCGP", o, i))),
            transmitters.Count == 0 ? null : new XElement("TTTCTN", transmitters.Select((o, i) => Org("TCTN", "TTCTN", "MSTTCTN", o, i))));
        return new XDocument(new XDeclaration("1.0", "UTF-8", null),
            new XElement("TKhai",
                new XElement("DLTKhai", new XAttribute("Id", "TKhai"), tt, nd),
                new XElement("DSCKS", new XElement("NNT"))));
    }
    private static XElement Flag(string name, bool v) => new(name, v ? 1 : 0);
    private static XElement? Opt(string name, string? v) => string.IsNullOrWhiteSpace(v) ? null : new XElement(name, v.Trim());

    /// <summary>Tờ khai lập trước 01/7/2026: bố cục cũ (PBan 2.1.0) — chỉ các loại hoá đơn / phương thức có trên mẫu cũ.</summary>
    public static XDocument BuildLegacyXml(EInvoiceRegistrationDoc d)
    {
        var tt = new XElement("TTChung",
            new XElement("PBan", LegacyFormatVersion),
            new XElement("MSo", FormCode),
            new XElement("Ten", FormName),
            new XElement("HThuc", d.Kind == "new" ? 1 : 2),
            new XElement("TNNT", d.CompanyName.Trim()),
            new XElement("MST", d.TaxCode?.Trim()),
            Opt("CQTQLy", d.TaxOfficeName),
            Opt("MCQTQLy", d.TaxOfficeCode),
            Opt("NLHe", d.ContactName),
            Opt("DCLHe", d.ContactAddress),
            Opt("DCTDTu", d.ContactEmail),
            Opt("DTLHe", d.ContactPhone),
            Opt("DDanh", d.Place),
            new XElement("NLap", D(d.RegDate)));
        var nd = new XElement("NDTKhai",
            new XElement("HTHDon", Flag("CMa", d.WithCode), Flag("KCMa", d.WithoutCode), Flag("CMTMTTien", d.CashRegister)),
            new XElement("HTGDLHDDT",
                Flag("CDLTTDCQT", d.WithoutCode && d.SendMethod == "direct"),
                Flag("CDLQTCTN", d.WithoutCode && d.SendMethod == "provider")),
            new XElement("PThuc", Flag("CDDu", d.WithoutCode && d.Modes.Contains("full")), Flag("CBTHop", d.WithoutCode && d.Modes.Contains("summary"))),
            new XElement("LHDSDung", InvoiceTypes.Where(kv => kv.Value.Legacy).Select(kv => Flag(kv.Value.Tag, d.InvoiceTypes.Contains(kv.Key)))),
            new XElement("DSCTSSDung", d.Certificates.Select((c, i) => new XElement("CTS",
                new XElement("STT", i + 1),
                new XElement("TTChuc", c.Issuer.Trim()),
                new XElement("Seri", c.Serial.Trim()),
                new XElement("TNgay", D(c.From)),
                new XElement("DNgay", D(c.To)),
                new XElement("HThuc", c.Action switch { "add" => 1, "extend" => 2, _ => 3 })))));
        return new XDocument(new XDeclaration("1.0", "UTF-8", null),
            new XElement("TKhai",
                new XElement("DLTKhai", new XAttribute("Id", "TKhai"), tt, nd),
                new XElement("DSCKS", new XElement("NNT"))));
    }
}
