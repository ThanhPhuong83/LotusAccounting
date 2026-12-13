using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Một báo cáo trong Trung tâm báo cáo (195): màn hình có sẵn + quyền cơ sở + đường dẫn API riêng để chặn phía máy chủ.</summary>
public sealed record ReportDef(string Code, string Module, string Group, string Name, string Perm, bool Confidential, string[] Routes);

/// <summary>Cấu hình riêng của đơn vị cho một báo cáo. RoleIds null = mọi vai trò có quyền cơ sở (báo cáo bảo mật: chỉ quản trị).</summary>
public sealed record ReportSetting(string ReportCode, bool Enabled, bool CanExport, string? DisplayName, int[]? RoleIds);

public sealed record ReportSettingInput(bool Enabled, bool CanExport, string? DisplayName, int[]? RoleIds);

/// <summary>Kết quả xét quyền một báo cáo của một người trong một đơn vị.</summary>
public sealed record ReportAccess(bool CanView, bool CanExport, string? Reason)
{
    public static readonly ReportAccess Full = new(true, true, null);
}

public static partial class ReportCatalog
{
    // Lazy: Defs nằm ở tệp partial khác — thứ tự khởi tạo trường tĩnh giữa các tệp partial không xác định.
    private static readonly Lazy<Dictionary<string, ReportDef>> ByCode = new(() => Defs.ToDictionary(d => d.Code, StringComparer.Ordinal));

    public static IReadOnlyList<ReportDef> All => Defs;

    public static ReportDef? Find(string? code) => code is not null && ByCode.Value.TryGetValue(code, out var d) ? d : null;

    /// <summary>Đường dẫn xuất / in (Excel, PDF, XML, tệp kê khai): cần quyền "được xuất" — không có thì chỉ xem trên màn hình.</summary>
    public static bool IsExportPath(string path)
    {
        var p = path.TrimEnd('/');
        var last = p[(p.LastIndexOf('/') + 1)..];
        return last is "xlsx" or "pdf" or "csv" or "xml" or "export" or "pdf-batch" or "warranty-pdf" or "pit-certificate";
    }

    /// <summary>Báo cáo có các đường dẫn này (đường dẫn dùng chung giữa nhiều báo cáo: được dùng nếu xem được ít nhất một).</summary>
    public static Dictionary<string, List<string>> OwnersByRoute()
    {
        var map = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var d in Defs)
            foreach (var r in d.Routes)
            {
                if (!map.TryGetValue(r, out var list)) map[r] = list = [];
                list.Add(d.Code);
            }
        return map;
    }

    /// <summary>Sổ / tổng hợp theo tài khoản 334 (phải trả người lao động) là số liệu lương theo từng người — xét theo báo cáo "Sổ chi tiết phải trả người lao động".</summary>
    public const string PayrollLedgerCode = "payroll/ledger-334";

    private static readonly string[] AccountRoutes = ["/reports/account-ledger", "/reports/account-summary"];

    /// <summary>
    /// Báo cáo quyết định quyền khi điều kiện lọc chạm số liệu bảo mật: sổ chi tiết / tổng hợp phát sinh của TK 334 chỉ người xem được
    /// báo cáo lương 334 mới xem được (dù vào từ Sổ chi tiết tài khoản). Trả null = xét theo các báo cáo có đường dẫn như thường.
    /// </summary>
    public static string? ConditionalOwner(string route, string? account)
        => account is not null && account.Trim().StartsWith("334", StringComparison.Ordinal)
           && AccountRoutes.Contains(route, StringComparer.OrdinalIgnoreCase) ? PayrollLedgerCode : null;

    /// <summary>
    /// Báo cáo xét quyền cho một yêu cầu: TK 334 → chỉ báo cáo lương 334; tài khoản khác → bỏ báo cáo lương 334 (màn đó chỉ xem TK 334,
    /// không được thành cửa xem sổ tài khoản khác khi các sổ kia bị tắt).
    /// </summary>
    public static string[] EffectiveOwners(string route, string? account, string[] owners)
    {
        if (ConditionalOwner(route, account) is { } c) return [c];
        if (!AccountRoutes.Contains(route, StringComparer.OrdinalIgnoreCase)) return owners;
        var rest = owners.Where(o => o != PayrollLedgerCode).ToArray();
        return rest.Length > 0 ? rest : owners;
    }
}

public static class ReportAccessRules
{
    public const int MaxDisplayName = 150;

    /// <summary>
    /// Xét quyền: quản trị luôn xem / xuất được (để cấu hình); còn lại cần quyền cơ sở của màn hình, báo cáo đang bật ở đơn vị, đúng vai trò được cấp
    /// (báo cáo bảo mật chưa cấp vai trò nào: chỉ quản trị). "Được xuất" mặc định có; tắt thì chỉ xem trên màn hình.
    /// </summary>
    public static ReportAccess Evaluate(ReportDef def, ReportSetting? s, bool isAdmin, Func<string, bool> hasPerm, int? roleId)
    {
        if (isAdmin) return ReportAccess.Full;
        if (!hasPerm(def.Perm)) return new(false, false, "Tài khoản chưa có quyền xem nhóm chức năng này.");
        if (s is { Enabled: false }) return new(false, false, "Báo cáo đã tắt ở đơn vị này.");
        if (s?.RoleIds is { } roles)
        {
            if (roleId is not { } r || !roles.Contains(r)) return new(false, false, "Báo cáo chỉ dành cho vai trò được cấp.");
        }
        else if (def.Confidential)
            return new(false, false, "Báo cáo bảo mật (lương) — quản trị cần cấp cho vai trò được xem.");
        return new(true, s?.CanExport ?? true, null);
    }

    /// <summary>Đường dẫn dùng chung: được dùng nếu xem được ít nhất một báo cáo; xuất được nếu ít nhất một báo cáo xem được cho xuất.</summary>
    public static ReportAccess Combine(IEnumerable<ReportAccess> list)
    {
        var all = list.ToList();
        if (all.Count == 0) return ReportAccess.Full;
        var viewable = all.Where(a => a.CanView).ToList();
        if (viewable.Count == 0) return all[0];
        return viewable.Any(a => a.CanExport) ? ReportAccess.Full : new(true, false, "Báo cáo này chỉ được xem trên màn hình, không được xuất / in.");
    }

    public static string DeniedMessage(ReportAccess a, bool export)
        => export && a.CanView ? "Báo cáo này chỉ được xem trên màn hình, không được xuất / in."
            : "Bạn không được xem báo cáo này: " + (a.Reason ?? "chưa được cấp quyền.");

    /// <summary>Kiểm dữ liệu cấu hình; trả về input đã chuẩn hoá.</summary>
    public static ReportSettingInput Validate(ReportSettingInput input, ISet<int> knownRoles)
    {
        var name = string.IsNullOrWhiteSpace(input.DisplayName) ? null : input.DisplayName.Trim();
        if (name is { Length: > MaxDisplayName }) throw new ErpException($"Tên hiển thị tối đa {MaxDisplayName} ký tự.");
        int[]? roles = null;
        if (input.RoleIds is not null)
        {
            roles = input.RoleIds.Distinct().Order().ToArray();
            var unknown = roles.Where(r => !knownRoles.Contains(r)).ToList();
            if (unknown.Count > 0) throw new ErpException("Vai trò không tồn tại: " + string.Join(", ", unknown) + ".");
        }
        return new(input.Enabled, input.CanExport, name, roles);
    }

    /// <summary>Cấu hình trùng mặc định (bật, được xuất, không đổi tên, không giới hạn vai trò) — xoá dòng thay vì lưu.</summary>
    public static bool IsDefault(ReportSettingInput s) => s.Enabled && s.CanExport && s.DisplayName is null && s.RoleIds is null;
}
