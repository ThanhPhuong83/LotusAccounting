using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

/// <summary>Xoá nợ phải thu khó đòi (TT 48/2019 Điều 8) và dự phòng giảm giá hàng tồn kho (Điều 4).</summary>
public class BadDebtTests
{
    [Fact]
    public void Provision_use_capped_by_item_provision_and_balance()
    {
        var r = BadDebtRules.SuggestProvisionUse([(20_000_000m, 6_000_000m), (10_000_000m, 10_000_000m), (5_000_000m, 0m)], 12_000_000m);
        Assert.Equal([6_000_000m, 6_000_000m, 0m], r);
        Assert.Equal([0m], BadDebtRules.SuggestProvisionUse([(1m, 1m)], -5m));
    }

    [Fact]
    public void Validate_rejects_over_provision_and_fractions()
    {
        Assert.Null(BadDebtRules.Validate([new(20_000_000, 6_000_000), new(5_000_000, 0)], 6_000_000));
        Assert.Contains("lớn hơn số dư dự phòng", BadDebtRules.Validate([new(20_000_000, 6_000_001)], 6_000_000));
        Assert.Contains("lớn hơn số xoá", BadDebtRules.Validate([new(100, 101)], 1_000));
        Assert.Contains("số lẻ", BadDebtRules.Validate([new(100.5m, 0)], 0));
        Assert.Contains("Chưa chọn", BadDebtRules.Validate([], 0));
    }

    [Fact]
    public void Lines_split_provision_and_expense()
    {
        var l = BadDebtRules.Lines(new(20_000_000, 6_000_000), "131", "2293", "6426");
        Assert.Equal([("2293", "131", 6_000_000m), ("6426", "131", 14_000_000m)], l);
        Assert.Single(BadDebtRules.Lines(new(5, 5), "131", "2293", "6426"));
        Assert.Equal(new DateTime(2036, 12, 31), BadDebtRules.TrackUntil(new DateTime(2026, 12, 31)));
    }

    [Fact]
    public void Inventory_provision_per_item()
    {
        Assert.Equal(15_000_000m, InventoryProvisionRules.Line(100, 100_000_000, 850_000));
        Assert.Equal(0m, InventoryProvisionRules.Line(100, 100_000_000, 1_200_000));   // giá trị thuần cao hơn giá gốc: không trích
        Assert.Equal(0m, InventoryProvisionRules.Line(0, 0, 1));
        Assert.Equal(3m, InventoryProvisionRules.Line(3, 10, 2.333m));                // làm tròn đồng
    }
}
