using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Tests;

public class AppModulesTests
{
    private static string Root([CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));

    private static readonly string[] Keys = [.. Regex.Matches(File.ReadAllText(Path.Combine(Root(), "web", "src", "screens", "registry.tsx")), @"\{ key: '([a-z]+/[a-z0-9-]+)'").Select(m => m.Groups[1].Value)];

    [Fact]
    public void Moi_ma_man_hinh_khai_trong_phan_he_deu_co_that()
    {
        Assert.True(Keys.Length > 300);
        foreach (var s in AppModules.All.SelectMany(m => m.Screens))
            Assert.True(s.EndsWith('/') ? Keys.Any(k => k.StartsWith(s)) : Keys.Contains(s), s);
    }

    [Fact]
    public void Moi_duong_dan_ghi_deu_co_that()
    {
        var code = string.Join("\n", Directory.GetFiles(Path.Combine(Root(), "src", "ScarletSails.Erp.Api", "Features"), "*.cs").Where(f => !f.EndsWith("ModuleEndpoints.cs")).Select(File.ReadAllText));
        foreach (var w in AppModules.All.SelectMany(m => m.Writes))
        {
            var parts = w.Trim('/').Split('/');
            Assert.True(code.Contains($"\"/{parts[0]}") && (parts.Length == 1 || code.Contains($"\"{parts[1]}\"") || code.Contains($"\"/{parts[1]}\"")), w);
        }
    }

    [Fact]
    public void Dung_tat_ca_thi_khong_an_khong_chan()
    {
        Assert.All(Keys, k => Assert.Null(AppModules.Hides(null, k)));
        Assert.Null(AppModules.Blocks(null, "POST", "/api/orders"));
        Assert.Null(AppModules.OfPackage(null));
        Assert.Null(AppModules.OfPackage("all"));
        Assert.Null(AppModules.Normalize(AppModules.All.Select(m => m.Code)));
    }

    [Fact]
    public void Goi_ke_toan_kho_giu_phan_loi_va_tai_san()
    {
        var on = AppModules.OfPackage("basic");
        foreach (var k in new[] { "gl/vouchers", "sales/invoices", "purchase/invoices", "inventory/stock-summary", "inventory/warehouses", "tax/filings", "assets/fixed", "sys/settings", "sys/modules" })
            Assert.True(AppModules.Hides(on, k) is null, k);
        foreach (var k in new[] { "sales/orders", "purchase/reorder", "assets/maintenance", "costing/run", "costing/flow", "inventory/quality", "inventory/spc", "payroll/batches", "crm/leads", "ai/assistant", "ai/anomalies", "gl/budgets", "tax/excise" })
            Assert.True(AppModules.Hides(on, k) is not null, k);
    }

    [Fact]
    public void Ghi_dich_danh_thang_nhom()
    {
        // Ngân sách bật, Dự án tắt: màn ngân sách dự án vẫn dùng và ghi được dự toán.
        var on = AppModules.Normalize(["budget"]);
        Assert.Null(AppModules.Hides(on, "project/budgets"));
        Assert.Equal("projects", AppModules.Hides(on, "project/progress")!.Code);
        Assert.Null(AppModules.Blocks(on, "PUT", "/api/projects/5/estimates"));
        Assert.Equal("projects", AppModules.Blocks(on, "POST", "/api/construction")!.Code);
        // Sản xuất bật, Hoạch định tắt.
        on = AppModules.Normalize(["production"]);
        Assert.Null(AppModules.Hides(on, "costing/run"));
        Assert.Equal("planning", AppModules.Hides(on, "costing/mrp")!.Code);
        // Định mức dùng chung: lắp ráp (Kho nâng cao) cũng cần; tắt cả hai mới ẩn.
        Assert.Null(AppModules.Hides(on, "costing/boms"));
        Assert.Null(AppModules.Hides(AppModules.OfPackage("trade"), "costing/boms"));
        Assert.Null(AppModules.Blocks(AppModules.OfPackage("trade"), "PUT", "/api/boms/5"));
        Assert.Equal("production", AppModules.Hides(AppModules.OfPackage("basic"), "costing/boms")!.Code);
        // Chi phí theo đơn hàng cần phân hệ Đơn hàng.
        Assert.Equal("orders", AppModules.Hides(on, "costing/order-costing")!.Code);
    }

    /// <summary>Danh sách gửi web cho cùng kết quả như máy chủ, với mọi gói và từng phân hệ tắt riêng.</summary>
    [Fact]
    public void Danh_sach_gui_web_khop_may_chu()
    {
        var sets = AppModules.Packages.Select(p => AppModules.OfPackage(p.Code)).Append([]).Append(["budget"]).Append(["assets", "production"])
            .Concat(AppModules.All.Select(x => AppModules.All.Where(m => m.Code != x.Code && !m.Requires.Contains(x.Code)).Select(m => m.Code).ToArray())).ToList();
        foreach (var on in sets)
        {
            var (hidden, shown) = AppModules.ScreenLists(on);
            foreach (var k in Keys)
                Assert.True((!shown.Contains(k) && hidden.Any(h => h == k || (h.EndsWith('/') && k.StartsWith(h)))) == AppModules.Hides(on, k) is not null, $"{string.Join(",", on!)} — {k}");
        }
    }

    [Fact]
    public void Chan_ghi_khong_chan_doc()
    {
        var on = AppModules.OfPackage("basic");
        Assert.Equal("orders", AppModules.Blocks(on, "POST", "/api/orders")!.Code);
        Assert.Equal("orders", AppModules.Blocks(on, "DELETE", "/api/orders/7")!.Code);
        Assert.Null(AppModules.Blocks(on, "GET", "/api/orders"));
        Assert.Null(AppModules.Blocks(on, "POST", "/api/trade-vouchers"));
        Assert.Null(AppModules.Blocks(on, "POST", "/api/assets"));
        Assert.Null(AppModules.Blocks(on, "POST", "/api/budget-control/check"));
        Assert.Null(AppModules.Blocks(on, "POST", "/api/promotions/apply"));
        Assert.Equal("pricing", AppModules.Blocks(on, "POST", "/api/promotions")!.Code);
        Assert.Equal("stock-plus", AppModules.Blocks(on, "POST", "/api/import/warehouse-bins")!.Code);
        Assert.Null(AppModules.Blocks(on, "POST", "/api/import/items"));
    }

    [Fact]
    public void Phu_thuoc_va_ma_sai()
    {
        Assert.Contains("Sản xuất", Assert.Throws<ErpException>(() => AppModules.Normalize(["planning"])).Message);
        Assert.Throws<ErpException>(() => AppModules.Normalize(["khong-co"]));
        Assert.Throws<ErpException>(() => AppModules.OfPackage("khong-co"));
        Assert.Equal(["orders", "assets"], AppModules.Normalize(["assets", "orders", "assets"])!);
        Assert.All(AppModules.Packages, p => Assert.NotNull(AppModules.OfPackage(p.Code)));
    }
}
