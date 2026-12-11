using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Tests;

/// <summary>Đọc giá trị ô khi nhập dữ liệu ban đầu từ Excel.</summary>
public class ImportRulesTests
{
    [Theory]
    [InlineData("1.234.567", 1234567)]
    [InlineData("1,234,567", 1234567)]
    [InlineData("1.234", 1234)]
    [InlineData("12,5", 12.5)]
    [InlineData("1.234,5", 1234.5)]
    [InlineData("1,234.5", 1234.5)]
    [InlineData("12.5", 12.5)]
    [InlineData("(1.000)", -1000)]
    [InlineData("-2 500", -2500)]
    public void Text_numbers_follow_vietnamese_or_international_grouping(string raw, double expected)
        => Assert.Equal((decimal)expected, ImportRules.Number(raw, "x"));

    [Fact]
    public void Numeric_cells_are_taken_as_is_not_guessed()
    {
        // Ô kiểu số 1.234 (vd 1,234 kg) giữ nguyên; chỉ ô chữ "1.234" mới hiểu là 1234.
        Assert.Equal(1.234m, ImportRules.Number(new Excel.Cell("1.234", 1.234m, null), "x"));
        Assert.Null(ImportRules.Number(new Excel.Cell("", null, null), "x"));
        Assert.Throws<ErpException>(() => ImportRules.Number("abc", "Giá"));
    }

    [Fact]
    public void Flags_types_and_methods_accept_vietnamese_words()
    {
        Assert.True(ImportRules.Flag("x", "a"));
        Assert.True(ImportRules.Flag("Có", "a"));
        Assert.False(ImportRules.Flag("không", "a"));
        Assert.Null(ImportRules.Flag(" ", "a"));
        Assert.Equal("material", ImportRules.ItemType("Nguyên vật liệu"));
        Assert.Equal("goods", ImportRules.ItemType("hàng hoá"));
        Assert.Equal("service", ImportRules.ItemType("Dịch vụ"));
        Assert.Equal("fifo", ImportRules.CostMethod("Nhập trước xuất trước"));
        Assert.Equal("specific", ImportRules.CostMethod("đích danh"));
        Assert.Throws<ErpException>(() => ImportRules.ItemType("xe máy"));
        Assert.Equal("fixed", ImportRules.AssetKind("TSCĐ"));
        Assert.Equal("fixed", ImportRules.AssetKind("Tài sản cố định"));
        Assert.Equal("tool", ImportRules.AssetKind("ccdc"));
        Assert.Equal("tool", ImportRules.AssetKind("Chi phí trả trước"));
        Assert.Null(ImportRules.AssetKind(""));
        Assert.Throws<ErpException>(() => ImportRules.AssetKind("nhà"));
        Assert.Equal(new DateTime(2026, 1, 31), ImportRules.Date("31/01/2026", "d"));
    }
}
