using ScarletSails.Erp.Api.Domain;
using Xunit;

namespace ScarletSails.Erp.Tests;

public class TradeImportTests
{
    private static TradeImport.Row R(int row, string type, string? no, string? partner = "KH01", decimal? price = 1000, int day = 5, string? inv = null, string? header = null)
        => new(row, type, no, new DateTime(2026, 3, day), partner, null, inv, null, header, "H01", null, 1, price, null, 10, null, null, null);

    [Theory]
    [InlineData("HD", "HD")]
    [InlineData("Hoá đơn bán", "HD")]
    [InlineData("mua hàng", "MH")]
    [InlineData("Phiếu nhập kho", "NK")]
    [InlineData("xuất kho", "XK")]
    [InlineData("PT", null)]
    public void Type_from_code_or_name(string raw, string? expected) => Assert.Equal(expected, TradeImport.TypeOf(raw));

    [Fact]
    public void Lines_with_same_number_form_one_document()
    {
        var g = TradeImport.GroupRows([R(2, "HD", "A1"), R(3, "HD", "a1"), R(4, "MH", "A1"), R(5, "HD", null), R(6, "HD", null)]);
        Assert.Equal(["2–3", "4", "5", "6"], g.Select(x => x.RowsLabel));
    }

    [Fact]
    public void Header_checks()
    {
        Assert.Null(TradeImport.HeaderProblem(new("HD", "A", [R(2, "HD", "A"), R(3, "HD", "A", partner: null)])));
        Assert.Contains("cùng ngày", TradeImport.HeaderProblem(new("HD", "A", [R(2, "HD", "A"), R(3, "HD", "A", day: 6)])));
        Assert.Contains("cùng một đối tượng", TradeImport.HeaderProblem(new("HD", "A", [R(2, "HD", "A"), R(3, "HD", "A", partner: "KH02")])));
        Assert.Contains("cùng ký hiệu, số, ngày hoá đơn", TradeImport.HeaderProblem(new("MH", "A", [R(2, "MH", "A", inv: "1"), R(3, "MH", "A", inv: "2")])));
        Assert.Contains("cần mã đối tượng", TradeImport.HeaderProblem(new("HD", null, [R(2, "HD", null, partner: null)])));
        Assert.Null(TradeImport.HeaderProblem(new("HD", null, [R(2, "HD", null, partner: null, header: "1111")]))); // bán lẻ thu tiền ngay
        Assert.Contains("cần đơn giá", TradeImport.HeaderProblem(new("MH", null, [R(2, "MH", null, price: null)])));
        Assert.Null(TradeImport.HeaderProblem(new("XK", null, [R(2, "XK", null, partner: null, price: null)])));
    }
}
