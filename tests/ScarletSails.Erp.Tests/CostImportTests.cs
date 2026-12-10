using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;
using Xunit;

namespace ScarletSails.Erp.Tests;

public class CostImportTests
{
    private static readonly DateTime D = new(2026, 3, 12);

    private static CostImport.Row R(int row, string? no, string? partner = "VT01", string src = "MH1", decimal amount = 100_000, string? method = null,
        DateTime? date = null, string? header = null, string? invNo = "456", string? series = "C26TVV")
        => new(row, no, date ?? D, partner, series, invNo, null, header, src, null, $"chi phí {row}", amount, 8, method);

    [Theory]
    [InlineData("giá trị", "value")]
    [InlineData("Theo giá trị", "value")]
    [InlineData("GT", "value")]
    [InlineData("số lượng", "quantity")]
    [InlineData("theo so luong", "quantity")]
    [InlineData("SL", "quantity")]
    [InlineData("quantity", "quantity")]
    public void MethodOf_reads_vietnamese_and_codes(string raw, string expected) => Assert.Equal(expected, CostImport.MethodOf(raw));

    [Fact]
    public void MethodOf_blank_is_default_and_unknown_throws()
    {
        Assert.Null(CostImport.MethodOf(null));
        Assert.Null(CostImport.MethodOf("  "));
        var e = Assert.Throws<ErpException>(() => CostImport.MethodOf("theo trọng lượng"));
        Assert.Contains("không hợp lệ", e.Message);
    }

    [Fact]
    public void SplitSources_trims_dedupes_keeps_order()
    {
        Assert.Equal(["NK00008", "NK00009", "1234"], CostImport.SplitSources(" NK00008, NK00009;nk00008\n1234 ,"));
        Assert.Empty(CostImport.SplitSources(null));
        Assert.Empty(CostImport.SplitSources(" , ;"));
    }

    [Fact]
    public void GroupRows_by_number_blank_number_is_own_voucher()
    {
        var groups = CostImport.GroupRows([R(2, "CP1"), R(3, "cp1"), R(4, null), R(5, "CP2"), R(6, null), R(7, "CP1")]);
        Assert.Equal(["2–7", "4", "5", "6"], groups.Select(g => g.RowsLabel));
        Assert.Equal(3, groups[0].Rows.Count);
        Assert.Null(groups[1].No);
    }

    [Fact]
    public void HeaderProblem_requires_same_header_fields()
    {
        Assert.Null(CostImport.HeaderProblem(CostImport.GroupRows([R(2, "CP1"), R(3, "CP1", partner: null, invNo: null, series: null)])[0]));
        Assert.Contains("cùng ngày", CostImport.HeaderProblem(CostImport.GroupRows([R(2, "CP1"), R(3, "CP1", date: D.AddDays(1))])[0]));
        Assert.Contains("nhà cung cấp", CostImport.HeaderProblem(CostImport.GroupRows([R(2, "CP1"), R(3, "CP1", partner: "VT02")])[0]));
        Assert.Contains("hoá đơn chi phí", CostImport.HeaderProblem(CostImport.GroupRows([R(2, "CP1"), R(3, "CP1", invNo: "457")])[0]));
        Assert.Contains("TK công nợ", CostImport.HeaderProblem(CostImport.GroupRows([R(2, "CP1", header: "331"), R(3, "CP1", header: "1111")])[0]));
        Assert.Contains("cách phân bổ", CostImport.HeaderProblem(CostImport.GroupRows([R(2, "CP1", method: "value"), R(3, "CP1", method: "quantity")])[0]));
    }

    [Fact]
    public void HeaderProblem_partner_needed_unless_paid_now_and_max_50_costs()
    {
        Assert.Contains("mã nhà cung cấp", CostImport.HeaderProblem(CostImport.GroupRows([R(2, null, partner: null)])[0]));
        Assert.Null(CostImport.HeaderProblem(CostImport.GroupRows([R(2, null, partner: null, header: "1111")])[0]));
        Assert.Null(CostImport.HeaderProblem(CostImport.GroupRows([R(2, null, partner: null, header: "1121")])[0]));
        var many = CostImport.GroupRows(Enumerable.Range(2, 51).Select(i => R(i, "CP9")))[0];
        Assert.Contains("tối đa 50", CostImport.HeaderProblem(many));
    }

    [Fact]
    public void Foreign_cost_rows_share_currency_and_rate()
    {
        var usd = R(2, "CP1") with { Currency = "usd", Rate = 25_400 };
        var g = CostImport.GroupRows([usd, R(3, "CP1") with { Currency = "USD" }])[0];
        Assert.Null(CostImport.HeaderProblem(g));
        Assert.Equal("USD", g.Currency);
        Assert.Equal(25_400, g.Rate);
        Assert.Equal("VND", CostImport.GroupRows([R(2, "CP2")])[0].Currency);
        Assert.Contains("cùng loại tiền", CostImport.HeaderProblem(CostImport.GroupRows([usd, R(3, "CP1")])[0]));
        Assert.Contains("cùng tỷ giá", CostImport.HeaderProblem(CostImport.GroupRows([usd, usd with { RowNo = 3, Rate = 25_000 }])[0]));
        Assert.Contains("chỉ ghi khi loại tiền khác VND", CostImport.HeaderProblem(CostImport.GroupRows([R(2, null) with { Rate = 25_000 }])[0]));
        Assert.Contains("phải lớn hơn 0", CostImport.HeaderProblem(CostImport.GroupRows([usd with { Rate = 0 }])[0]));
    }
}
