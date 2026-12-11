using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

public class InputInvoiceTests
{
    private static InputInvoices.Booked B(decimal net, decimal vat) => new(1, "MH", "MH1", net, vat);

    [Fact]
    public void Trang_thai_doi_chieu()
    {
        Assert.Equal("booked", InputInvoices.Status(false, 1_000_000, 100_000, [B(1_000_000, 100_005)], false));   // lệch làm tròn ≤ 10 đ
        Assert.Equal("diff", InputInvoices.Status(false, 1_000_000, 100_000, [B(1_000_000, 90_000)], false));
        Assert.Equal("dup", InputInvoices.Status(false, 1_000_000, 100_000, [B(1_000_000, 100_000), B(1_000_000, 100_000)], false));
        Assert.Equal("pending", InputInvoices.Status(false, 1_000_000, 100_000, [], true));
        Assert.Equal("missing", InputInvoices.Status(false, 1_000_000, 100_000, [], false));
        Assert.Equal("ignored", InputInvoices.Status(true, 1_000_000, 100_000, [], true));
    }

    [Fact]
    public void Nhom_thue_tu_dong_hoa_don_don_chenh_vao_nhom_lon_nhat()
    {
        // Chiết khấu cả hoá đơn 50.000 và thuế làm tròn theo người bán.
        var g = InputInvoices.Groups([(10m, 1_000_000m), (5m, 200_000m)], 1_150_000, 105_001);
        Assert.Equal([(10m, 950_000m, 95_001m), (5m, 200_000m, 10_000m)], g.Select(x => (x.Rate, x.Base, x.Vat)).ToList());
    }

    [Fact]
    public void Chon_hoa_don_mua_cho_hoa_don_khop_tien()
    {
        var pend = new List<(long, decimal)> { (1, 300_000), (2, 500_000), (3, 200_000), (4, 700_000) };
        Assert.Equal([2L], InputInvoices.PickPurchases(500_000, pend));
        Assert.Equal([4L], InputInvoices.PickPurchases(700_000, pend));          // một hoá đơn mua khớp trước tổ hợp 2 + 3
        Assert.Equal([1L, 4L], InputInvoices.PickPurchases(1_000_000, pend));    // ít hoá đơn mua nhất
        Assert.Empty(InputInvoices.PickPurchases(123, pend));
    }
}
