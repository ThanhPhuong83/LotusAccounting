using System.Text.RegularExpressions;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Features;
using ScarletSails.Erp.Api.Infrastructure;
using Xunit;

namespace ScarletSails.Erp.Tests;

public class ReportCenterTests
{
    private static readonly ReportDef Gl = new("gl/x", "gl", "Sổ sách", "Sổ X", Perm.ReportView, false, ["/reports/x"]);
    private static readonly ReportDef Pay = new("payroll/x", "payroll", "Sổ sách", "Lương X", Perm.ReportView, true, ["/payroll/x"]);
    private static bool Has(string p) => p == Perm.ReportView;
    private static ReportSetting S(bool enabled = true, bool export = true, int[]? roles = null) => new("gl/x", enabled, export, null, roles);

    [Fact]
    public void Catalog_codes_unique_routes_wellformed()
    {
        Assert.Equal(ReportCatalog.All.Count, ReportCatalog.All.Select(d => d.Code).Distinct().Count());
        Assert.True(ReportCatalog.All.Count >= 119);
        foreach (var d in ReportCatalog.All)
        {
            Assert.All(d.Routes, r => Assert.Matches("^/[a-z0-9{}/-]+$", r));
            Assert.Contains(d.Perm, Perm.All);
            Assert.False(string.IsNullOrWhiteSpace(d.Name));
        }
    }

    [Fact]
    public void Catalog_matches_web_registry()
    {
        // Mã báo cáo = khoá màn hình ở web: đổi / xoá màn hình phải sửa danh mục, không để lệch âm thầm.
        var dir = new DirectoryInfo(Path.GetDirectoryName(SourcePath())!);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "web", "src", "screens", "registry.tsx"))) dir = dir.Parent;
        Assert.NotNull(dir);
        var reg = File.ReadAllText(Path.Combine(dir.FullName, "web", "src", "screens", "registry.tsx"));
        var screens = Regex.Matches(reg, @"\{ key: '([^']+)', title: '([^']*)', module: '([^']+)', group: '([^']+)', perm: '([^']+)'")
            .ToDictionary(m => m.Groups[1].Value, m => (Title: m.Groups[2].Value, Module: m.Groups[3].Value, Perm: m.Groups[5].Value));
        foreach (var d in ReportCatalog.All)
        {
            Assert.True(screens.TryGetValue(d.Code, out var s), "Không có màn hình " + d.Code);
            Assert.Equal((s.Module, s.Perm), (d.Module, d.Perm));
        }
    }

    private static string SourcePath([System.Runtime.CompilerServices.CallerFilePath] string p = "") => p;

    [Fact]
    public void Payroll_reports_confidential_by_default()
    {
        var conf = ReportCatalog.All.Where(d => d.Confidential).Select(d => d.Code).Order().ToArray();
        Assert.Equal(["payroll/employee-summary", "payroll/ledger-334", "payroll/payslips", "payroll/pit", "payroll/summary"], conf);
    }

    [Theory]
    [InlineData("/reports/financial/xlsx", true)]
    [InlineData("/reports/financial/pdf", true)]
    [InlineData("/tax/vat-return/xml", true)]
    [InlineData("/tax/cit-annual/export", true)]
    [InlineData("/reports/debt-confirmation/pdf-batch", true)]
    [InlineData("/payroll/pit-certificate", true)]
    [InlineData("/reports/financial", false)]
    [InlineData("/reports/pdf-like", false)]
    public void Export_paths(string path, bool export) => Assert.Equal(export, ReportCatalog.IsExportPath(path));

    [Fact]
    public void Admin_always_full() => Assert.Equal(ReportAccess.Full, ReportAccessRules.Evaluate(Pay, S(enabled: false), true, _ => false, null));

    [Fact]
    public void Needs_base_perm() => Assert.False(ReportAccessRules.Evaluate(Gl, null, false, _ => false, 1).CanView);

    [Fact]
    public void Default_is_view_and_export() => Assert.Equal(ReportAccess.Full, ReportAccessRules.Evaluate(Gl, null, false, Has, 1));

    [Fact]
    public void Disabled_hides()
    {
        var a = ReportAccessRules.Evaluate(Gl, S(enabled: false), false, Has, 1);
        Assert.False(a.CanView);
        Assert.Contains("đã tắt", a.Reason);
    }

    [Fact]
    public void View_only_when_export_off()
    {
        var a = ReportAccessRules.Evaluate(Gl, S(export: false), false, Has, 1);
        Assert.Equal((true, false), (a.CanView, a.CanExport));
    }

    [Fact]
    public void Role_restriction()
    {
        Assert.True(ReportAccessRules.Evaluate(Gl, S(roles: [2, 3]), false, Has, 3).CanView);
        Assert.False(ReportAccessRules.Evaluate(Gl, S(roles: [2, 3]), false, Has, 4).CanView);
        Assert.False(ReportAccessRules.Evaluate(Gl, S(roles: [2, 3]), false, Has, null).CanView);
        Assert.False(ReportAccessRules.Evaluate(Gl, S(roles: []), false, Has, 2).CanView);
    }

    [Fact]
    public void Confidential_needs_role_grant()
    {
        Assert.False(ReportAccessRules.Evaluate(Pay, null, false, Has, 2).CanView);
        Assert.Contains("bảo mật", ReportAccessRules.Evaluate(Pay, null, false, Has, 2).Reason);
        Assert.True(ReportAccessRules.Evaluate(Pay, new("payroll/x", true, true, null, [2]), false, Has, 2).CanView);
        // Đã cấp vai trò nhưng thiếu quyền cơ sở: vẫn không xem được.
        Assert.False(ReportAccessRules.Evaluate(Pay, new("payroll/x", true, true, null, [2]), false, _ => false, 2).CanView);
    }

    [Fact]
    public void Shared_route_any_viewable()
    {
        var denied = new ReportAccess(false, false, "x");
        var viewOnly = new ReportAccess(true, false, null);
        Assert.Equal(ReportAccess.Full, ReportAccessRules.Combine([denied, ReportAccess.Full]));
        Assert.Equal((true, false), (ReportAccessRules.Combine([denied, viewOnly]).CanView, ReportAccessRules.Combine([denied, viewOnly]).CanExport));
        Assert.Equal(ReportAccess.Full, ReportAccessRules.Combine([viewOnly, ReportAccess.Full]));
        Assert.False(ReportAccessRules.Combine([denied, denied]).CanView);
    }

    [Fact]
    public void Denied_messages()
    {
        Assert.Contains("chỉ được xem trên màn hình", ReportAccessRules.DeniedMessage(new(true, false, null), true));
        Assert.Contains("Báo cáo đã tắt", ReportAccessRules.DeniedMessage(new(false, false, "Báo cáo đã tắt ở đơn vị này."), true));
    }

    [Fact]
    public void Ledger_shared_by_books()
    {
        var owners = ReportCatalog.OwnersByRoute()["/reports/account-ledger"];
        Assert.Contains("gl/account-ledger", owners);
        Assert.Contains("cash/cash-book", owners);
        Assert.Contains(ReportCatalog.PayrollLedgerCode, owners);
    }

    [Theory]
    [InlineData("/reports/account-ledger", "3341", "payroll/ledger-334")]
    [InlineData("/reports/account-ledger", " 334", "payroll/ledger-334")]
    [InlineData("/reports/account-summary", "334", "payroll/ledger-334")]
    [InlineData("/reports/account-ledger", "1111", null)]
    [InlineData("/reports/account-ledger", null, null)]
    [InlineData("/reports/fx-ledger", "3341", null)]
    public void Account_334_is_payroll(string route, string? account, string? owner) => Assert.Equal(owner, ReportCatalog.ConditionalOwner(route, account));

    [Fact]
    public void Payroll_ledger_not_a_door_to_other_accounts()
    {
        string[] owners = ["gl/account-ledger", "cash/cash-book", ReportCatalog.PayrollLedgerCode];
        Assert.Equal([ReportCatalog.PayrollLedgerCode], ReportCatalog.EffectiveOwners("/reports/account-ledger", "3341", owners));
        Assert.Equal(["gl/account-ledger", "cash/cash-book"], ReportCatalog.EffectiveOwners("/reports/account-ledger", "1111", owners));
        Assert.Equal(["gl/account-ledger", "cash/cash-book"], ReportCatalog.EffectiveOwners("/reports/account-ledger", null, owners));
        Assert.Equal(owners, ReportCatalog.EffectiveOwners("/reports/trial-balance", "1111", owners));
    }

    [Fact]
    public void Validate_normalizes()
    {
        var known = new HashSet<int> { 1, 2, 3 };
        var s = ReportAccessRules.Validate(new(true, false, "  Sổ quỹ  ", [3, 1, 3]), known);
        Assert.Equal("Sổ quỹ", s.DisplayName);
        Assert.Equal([1, 3], s.RoleIds);
        Assert.Null(ReportAccessRules.Validate(new(true, true, "   ", null), known).DisplayName);
        Assert.Throws<ErpException>(() => ReportAccessRules.Validate(new(true, true, null, [9]), known));
        Assert.Throws<ErpException>(() => ReportAccessRules.Validate(new(true, true, new string('a', 151), null), known));
    }

    [Fact]
    public void Per_user_grant()
    {
        // chỉ người dùng 7 (không giới hạn vai trò): vai trò khác bị chặn, người 7 xem được
        var onlyUser = new ReportSetting("gl/x", true, true, null, null, [7]);
        Assert.False(ReportAccessRules.Evaluate(Gl, onlyUser, false, Has, 3, 8).CanView);
        Assert.Contains("người dùng", ReportAccessRules.Evaluate(Gl, onlyUser, false, Has, 3, 8).Reason);
        Assert.True(ReportAccessRules.Evaluate(Gl, onlyUser, false, Has, 3, 7).CanView);
        // vai trò 2 hoặc người 7
        var both = new ReportSetting("gl/x", true, false, null, [2], [7]);
        Assert.True(ReportAccessRules.Evaluate(Gl, both, false, Has, 2, 9).CanView);
        Assert.Equal(new ReportAccess(true, false, null), ReportAccessRules.Evaluate(Gl, both, false, Has, 5, 7));
        Assert.False(ReportAccessRules.Evaluate(Gl, both, false, Has, 5, 9).CanView);
        // báo cáo bảo mật cấp riêng người; vẫn cần quyền cơ sở
        Assert.True(ReportAccessRules.Evaluate(Pay, new("payroll/x", true, true, null, null, [7]), false, Has, null, 7).CanView);
        Assert.False(ReportAccessRules.Evaluate(Pay, new("payroll/x", true, true, null, null, [7]), false, _ => false, null, 7).CanView);
        // kiểm dữ liệu: chuẩn hoá, người lạ → lỗi, danh sách rỗng không kèm vai trò = không giới hạn
        var v = ReportAccessRules.Validate(new(true, true, null, null, [9, 7, 9]), new HashSet<int>(), new HashSet<int> { 7, 9 });
        Assert.Equal([7, 9], v.UserIds);
        Assert.Throws<ErpException>(() => ReportAccessRules.Validate(new(true, true, null, null, [8]), new HashSet<int>(), new HashSet<int> { 7 }));
        Assert.True(ReportAccessRules.IsDefault(ReportAccessRules.Validate(new(true, true, null, null, []), new HashSet<int>(), new HashSet<int>())));
        Assert.False(ReportAccessRules.IsDefault(new(true, true, null, null, [7])));
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(120, true)]
    [InlineData(-1, false)]
    [InlineData(121, false)]
    public void Usage_keep_months(int months, bool ok)
    {
        if (ok) Assert.Equal(months, ReportAccessRules.ValidateUsageKeepMonths(months));
        else Assert.Throws<ErpException>(() => ReportAccessRules.ValidateUsageKeepMonths(months));
    }

    [Fact]
    public void Default_setting_detection()
    {
        Assert.True(ReportAccessRules.IsDefault(new(true, true, null, null)));
        Assert.False(ReportAccessRules.IsDefault(new(true, false, null, null)));
        Assert.False(ReportAccessRules.IsDefault(new(true, true, "X", null)));
        Assert.False(ReportAccessRules.IsDefault(new(true, true, null, [])));
    }

    [Fact]
    public void Ai_payroll_tool_follows_report()
    {
        Assert.Equal(ReportGate.ReportPermPrefix + "payroll/summary", AssistantTools.PermOf("payroll_summary"));
        Assert.NotNull(ReportCatalog.Find("payroll/summary"));
    }
}
