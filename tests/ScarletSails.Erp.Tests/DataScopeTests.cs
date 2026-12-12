using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Tests;

/// <summary>Phạm vi dữ liệu theo người dùng (164): chứng từ / đơn hàng / đề nghị trong phạm vi; quy tắc xung đột quyền.</summary>
public class DataScopeTests
{
    private static readonly DataScope Wh = new([1, 2], null, null);
    private static readonly DataScope Dept = new(null, [10, 11], null);
    private static readonly DataScope WhDept = new([1], [10], null);
    private static readonly DataScope Proj = new(null, null, [100]);

    [Fact]
    public void Unrestricted_user_passes_everything()
    {
        Assert.False(DataScope.None.Restricted);
        Assert.Null(DataScopeRules.CheckVoucher(DataScope.None, [new ScopeLine(null, null, null, null)], trade: false));
        Assert.Null(DataScopeRules.CheckOrder(DataScope.None, null, [null]));
        Assert.Null(DataScopeRules.CheckCashRequest(DataScope.None, null, null));
    }

    [Fact]
    public void Warehouse_scope_checks_every_warehouse_on_trade_lines()
    {
        Assert.Null(DataScopeRules.CheckVoucher(Wh, [new ScopeLine(1, null, null, null), new ScopeLine(2, 1, null, null)], trade: true));
        // Chuyển sang kho ngoài phạm vi
        Assert.Contains("Dòng 2: kho ngoài phạm vi", DataScopeRules.CheckVoucher(Wh, [new ScopeLine(1, null, null, null), new ScopeLine(1, 3, null, null)], trade: true));
        // Chỉ giới hạn kho: chứng từ không có kho (dịch vụ, phiếu chi) không lập được
        Assert.Contains("không mang chiều nào", DataScopeRules.CheckVoucher(Wh, [new ScopeLine(null, null, null, null)], trade: true));
        Assert.Contains("không mang chiều nào", DataScopeRules.CheckVoucher(Wh, [new ScopeLine(null, null, 5, 10)], trade: false));
    }

    [Fact]
    public void Department_scope_requires_every_line_tagged_in_scope()
    {
        Assert.Null(DataScopeRules.CheckVoucher(Dept, [new ScopeLine(null, null, null, 10), new ScopeLine(null, null, null, 11)], trade: false));
        Assert.Contains("Dòng 2: chọn mã thống kê", DataScopeRules.CheckVoucher(Dept, [new ScopeLine(null, null, null, 10), new ScopeLine(null, null, null, null)], trade: false));
        Assert.Contains("Dòng 1: mã thống kê (bộ phận) ngoài phạm vi", DataScopeRules.CheckVoucher(Dept, [new ScopeLine(null, null, null, 12)], trade: false));
        Assert.Contains("phải có dòng", DataScopeRules.CheckVoucher(Dept, [], trade: false));
    }

    [Fact]
    public void Warehouse_and_department_both_apply_on_trade_vouchers()
    {
        Assert.Null(DataScopeRules.CheckVoucher(WhDept, [new ScopeLine(1, null, null, 10)], trade: true));
        Assert.Contains("chọn mã thống kê", DataScopeRules.CheckVoucher(WhDept, [new ScopeLine(1, null, null, null)], trade: true));
        Assert.Contains("kho ngoài phạm vi", DataScopeRules.CheckVoucher(WhDept, [new ScopeLine(2, null, null, 10)], trade: true));
        // Phiếu chi (không kho) chỉ cần bộ phận
        Assert.Null(DataScopeRules.CheckVoucher(WhDept, [new ScopeLine(null, null, null, 10)], trade: false));
    }

    [Fact]
    public void Project_scope_checks_credit_side_job_too()
    {
        Assert.Null(DataScopeRules.CheckVoucher(Proj, [new ScopeLine(null, null, 100, null, 100)], trade: false));
        Assert.Contains("vụ việc (dự án) ngoài phạm vi", DataScopeRules.CheckVoucher(Proj, [new ScopeLine(null, null, 100, null, 200)], trade: false));
        Assert.Contains("chọn vụ việc", DataScopeRules.CheckVoucher(Proj, [new ScopeLine(null, null, null, null)], trade: false));
    }

    [Fact]
    public void Orders_scope_by_line_department_and_order_job()
    {
        Assert.Null(DataScopeRules.CheckOrder(Dept, null, [10, 11]));
        Assert.Contains("Dòng 2: chọn mã thống kê", DataScopeRules.CheckOrder(Dept, null, [10, null]));
        Assert.Contains("ngoài phạm vi", DataScopeRules.CheckOrder(Proj, 200, []));
        Assert.Null(DataScopeRules.CheckOrder(Proj, 100, []));
        // Chỉ giới hạn dự án, đơn chưa gán vụ việc → không lập được
        Assert.Contains("không lập được đơn hàng", DataScopeRules.CheckOrder(Proj, null, [null]));
        Assert.Contains("không lập được đơn hàng", DataScopeRules.CheckOrder(Wh, null, [10]));
    }

    [Fact]
    public void Purchase_order_lines_carry_their_own_project()
    {
        // Đề nghị mua / đơn mua (165): vụ việc theo dòng — mọi dòng phải có vụ việc thuộc phạm vi.
        Assert.Null(DataScopeRules.CheckOrder(Proj, null, [null, null], [100, 100]));
        Assert.Contains("Dòng 2: chọn vụ việc", DataScopeRules.CheckOrder(Proj, null, [null, null], [100, null]));
        Assert.Contains("Dòng 1: vụ việc (dự án) ngoài phạm vi", DataScopeRules.CheckOrder(Proj, null, [null], [200]));
        // Dòng không ghi vụ việc lấy vụ việc của đơn
        Assert.Null(DataScopeRules.CheckOrder(Proj, 100, [null, null], [null, 100]));
    }

    [Fact]
    public void Cash_requests_scope_by_department_and_project()
    {
        Assert.Null(DataScopeRules.CheckCashRequest(Dept, null, 11));
        Assert.Contains("Chọn mã thống kê", DataScopeRules.CheckCashRequest(Dept, null, null));
        Assert.Contains("ngoài phạm vi", DataScopeRules.CheckCashRequest(Proj, 101, null));
        Assert.Contains("chỉ có kho", DataScopeRules.CheckCashRequest(Wh, null, null));
    }

    [Fact]
    public void Sod_defaults_are_valid_and_evaluate_pairs()
    {
        Assert.Equal(SodRules.Defaults.Length, SodRules.Defaults.Select(r => r.Code).Distinct().Count());
        foreach (var r in SodRules.Defaults)
        {
            Assert.Contains(r.PermA, Perm.All);
            Assert.Contains(r.PermB, Perm.All);
            Assert.NotEqual(r.PermA, r.PermB);
        }
        var rules = SodRules.Defaults.Select(r => (r.Code, r.Name, r.PermA, r.PermB, (string?)r.Risk)).ToList();
        var hits = SodRules.Evaluate(false, ["voucher.edit", "voucher.post", "report.view"], rules);
        Assert.Equal(["SOD-01"], hits.Select(h => h.Code));
        Assert.Empty(SodRules.Evaluate(false, ["voucher.view", "report.view"], rules));
        Assert.Equal(rules.Count, SodRules.Evaluate(true, [], rules).Count);   // quản trị: mọi quy tắc
        Assert.Throws<ErpException>(() => SodRules.Validate("X1", "Tên", "voucher.edit", "voucher.edit", Perm.All));
        Assert.Throws<ErpException>(() => SodRules.Validate("X1", "Tên", "voucher.edit", "khong.co", Perm.All));
        Assert.Null(SodRules.Validate("X1", "Tên", "voucher.edit", "cash.approve", Perm.All));
    }
}
