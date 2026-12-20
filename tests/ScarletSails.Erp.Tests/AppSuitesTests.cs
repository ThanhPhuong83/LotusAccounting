using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Tests;

/// <summary>Phân hệ lớn (319): ghép đánh dấu của đơn vị; bảng mặc định ở web/src/screens/suites.ts trỏ đúng màn có thật.</summary>
public class AppSuitesTests
{
    private static string Screens(string file, [CallerFilePath] string here = "") => File.ReadAllText(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "web", "src", "screens", file));

    private static readonly string[] Keys = [.. Regex.Matches(Screens("registry.tsx"), @"\{ key: '([a-z]+/[a-z0-9-]+)'").Select(m => m.Groups[1].Value)];

    [Fact]
    public void Danh_dau_mac_dinh_tro_man_co_that()
    {
        var src = Screens("suites.ts");
        var marks = Regex.Matches(src[src.IndexOf("export const OWN", StringComparison.Ordinal)..src.IndexOf("const has =", StringComparison.Ordinal)], @"'([a-z]+/[a-z0-9-]+)'").Select(m => m.Groups[1].Value).ToList();
        Assert.True(marks.Count > 50);
        foreach (var k in marks)
            Assert.True(k.EndsWith("/flow") || (k.EndsWith('-') ? Keys.Any(x => x.StartsWith(k)) : Keys.Contains(k)), k);
    }

    [Fact]
    public void Web_va_may_chu_cung_danh_sach_phan_he()
    {
        var src = Screens("suites.ts");
        Assert.Equal(AppSuites.All, Regex.Matches(src, @"\{ key: '([a-z]+)', title: '([^']+)', name:").Select(m => (m.Groups[1].Value, m.Groups[2].Value)));
    }

    [Fact]
    public void Ghep_thay_doi_vao_phan_da_luu()
    {
        var a = AppSuites.Merge(null, new Dictionary<string, string[]?> { ["inventory/items"] = ["wms", "acc", "wms"], ["sales/items"] = [] })!;
        Assert.Equal(["acc", "wms"], a["inventory/items"]);
        Assert.Empty(a["sales/items"]);
        // Chức năng không gửi lên thì giữ nguyên; null = về mặc định; hết phần riêng thì trả null.
        var b = AppSuites.Merge(a, new Dictionary<string, string[]?> { ["sales/items"] = null })!;
        Assert.Equal(["inventory/items"], b.Keys);
        Assert.Null(AppSuites.Merge(b, new Dictionary<string, string[]?> { ["inventory/items"] = null }));
    }

    [Theory]
    [InlineData("inventory/items", "erp")]
    [InlineData("Inventory Items", "acc")]
    [InlineData("items", "acc")]
    public void Ma_sai_bi_chan(string key, string suite)
        => Assert.Throws<ErpException>(() => AppSuites.Merge(null, new Dictionary<string, string[]?> { [key] = [suite] }));

    [Fact]
    public void Nhat_ky_neu_ten_phan_he_va_rut_gon()
    {
        Assert.Equal("Đánh dấu phân hệ cho 3 chức năng: a/b: Kế toán + WMS; c/d: mặc định; e/f: không phân hệ nào",
            AppSuites.Describe(new Dictionary<string, string[]?> { ["a/b"] = ["wms", "acc"], ["c/d"] = null, ["e/f"] = [] }));
        Assert.EndsWith("; …", AppSuites.Describe(Enumerable.Range(0, 30).ToDictionary(i => $"a/b{i}", _ => (string[]?)["acc"])));
    }
}
