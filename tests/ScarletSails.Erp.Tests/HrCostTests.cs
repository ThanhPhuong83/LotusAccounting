using ScarletSails.Erp.Api.Features;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Tests;

/// <summary>Chi phí nhân sự khác từ HRM: kiểm dòng và khớp mã số thuế.</summary>
public class HrCostTests
{
    [Fact]
    public void Lines_merge_same_supplier_and_description()
    {
        var lines = HrCostService.Normalize([
            new(" Bếp ăn An Bình ", "0101234567", 100, 3_000_000, null),
            new("bếp ăn an bình", null, 20, 600_000, null),
            new("Bếp ăn An Bình", null, 5, 150_000, "vãng lai"),
        ]);
        Assert.Equal(2, lines.Count);
        Assert.Equal("Bếp ăn An Bình", lines[0].Supplier);
        Assert.Equal(3_600_000, lines[0].Amount);
        Assert.Equal(120, lines[0].Quantity);
        Assert.Equal("0101234567", lines[0].TaxCode);
    }

    [Fact]
    public void Lines_keep_departments_apart()
    {
        var lines = HrCostService.Normalize([
            new("Nhà xe", null, 10, 1_000_000, "Tuyến T1", "XUONG"),
            new("Nhà xe", null, 2, 200_000, "Tuyến T1", " xuong "),
            new("Nhà xe", null, 3, 300_000, "Tuyến T1", "VP"),
            new("Nhà xe", null, null, 50_000, "Tuyến T1", "  "),
        ]);
        Assert.Equal(3, lines.Count);
        Assert.Equal(1_200_000, lines.Single(l => l.Department == "XUONG").Amount);
        Assert.Null(lines.Last().Department);
    }

    [Theory]
    [InlineData("", 1000, "chưa có tên")]
    [InlineData("NCC", 0, "lớn hơn 0")]
    [InlineData("NCC", 1000.5, "số lẻ")]
    public void Bad_lines_are_rejected(string supplier, double amount, string message)
    {
        var e = Assert.Throws<ErpException>(() => HrCostService.Normalize([new(supplier, null, null, (decimal)amount, null)]));
        Assert.Contains(message, e.Message);
    }

    [Fact]
    public void Empty_batch_is_rejected_for_connection_test()
        => Assert.Contains("không có dòng", Assert.Throws<ErpException>(() => HrCostService.Normalize([])).Message);

    [Theory]
    [InlineData("0101 234 567", "0101234567")]
    [InlineData("0101234567-001", "0101234567-001")]
    [InlineData("123", null)]
    [InlineData(null, null)]
    public void Tax_codes_compare_by_digits(string? raw, string? key) => Assert.Equal(key, HrCostCategories.TaxKey(raw));

    [Fact]
    public void Unknown_category_is_rejected()
    {
        Assert.Equal("canteen", HrCostCategories.Check(" Canteen "));
        Assert.Throws<ErpException>(() => HrCostCategories.Check("hotel"));
    }
}
