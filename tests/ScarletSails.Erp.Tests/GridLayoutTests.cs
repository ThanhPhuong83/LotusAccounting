using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

public class GridLayoutTests
{
    private static readonly string[] Cols = ["code", "name", "phone", "debt"];

    [Theory]
    [InlineData("cat-partners", true)]
    [InlineData("report/sales.v2:main", true)]
    [InlineData("", false)]
    [InlineData("a b", false)]
    [InlineData("x'; drop", false)]
    public void Key(string key, bool ok) => Assert.Equal(ok, GridLayoutRules.KeyOk(key));

    [Fact]
    public void Normalize_drops_unknown_columns_and_blank_titles()
    {
        var (c, e) = GridLayoutRules.Normalize(new GridLayoutInput
        {
            Columns = Cols, Hidden = ["phone", "ghost"], ColOrder = ["name", "ghost", "code", "name"],
            Titles = new() { ["name"] = "  Tên khách  ", ["code"] = " ", ["ghost"] = "x" }, Widths = new() { ["debt"] = 140, ["ghost"] = 90 }, Frozen = 1,
        });
        Assert.Empty(e);
        Assert.Equal(["phone"], c.Hidden);
        Assert.Equal(["name", "code"], c.ColOrder);
        Assert.Equal(new Dictionary<string, string> { ["name"] = "Tên khách" }, c.Titles);
        Assert.Equal(new Dictionary<string, int> { ["debt"] = 140 }, c.Widths);
    }

    [Fact]
    public void Cannot_hide_all() => Assert.Contains(GridLayoutRules.Normalize(new GridLayoutInput { Columns = Cols, Hidden = Cols }).Errors, x => x.Contains("ít nhất một cột"));

    [Fact]
    public void Needs_columns() => Assert.Contains(GridLayoutRules.Normalize(new GridLayoutInput()).Errors, x => x.Contains("Thiếu danh sách cột"));

    [Theory]
    [InlineData(39)]
    [InlineData(1001)]
    public void Width_range(int w)
        => Assert.Contains(GridLayoutRules.Normalize(new GridLayoutInput { Columns = Cols, Widths = new() { ["code"] = w } }).Errors, x => x.Contains("Độ rộng"));

    [Fact]
    public void Frozen_range() => Assert.Contains(GridLayoutRules.Normalize(new GridLayoutInput { Columns = Cols, Frozen = 11 }).Errors, x => x.Contains("10 cột"));

    [Fact]
    public void Long_title() => Assert.Contains(GridLayoutRules.Normalize(new GridLayoutInput { Columns = Cols, Titles = new() { ["code"] = new string('x', 101) } }).Errors,
        x => x.Contains("100 ký tự"));
}
