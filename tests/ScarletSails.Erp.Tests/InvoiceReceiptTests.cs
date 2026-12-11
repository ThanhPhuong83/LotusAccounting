using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

public class InvoiceReceiptTests
{
    [Fact]
    public void Nhom_mac_dinh_theo_thue_suat_mat_hang_chi_phi_cua_nguoi_ban_vao_nhom_lon_nhat()
    {
        var g = InvoiceReceipts.DefaultGroups([(10m, 1_000_000m), (5m, 300_000m), (10m, 500_000m), (null, 200_000m)], 50_000m);
        Assert.Equal([(10m, 1_550_000m, 155_000m), (5m, 300_000m, 15_000m), (null, 200_000m, 0m)],
            g.Select(x => (x.Rate, x.Base, x.Vat)).ToList());
    }

    [Fact]
    public void Kiem_tien_hang_phai_khop_tien_da_ghi()
    {
        Assert.Null(InvoiceReceipts.Check("MH1", 1_300_000, [new(10, 1_000_000, 100_000), new(5, 300_000, 15_000)]));
        Assert.Contains("khác tiền hàng đã ghi", InvoiceReceipts.Check("MH1", 1_300_000, [new(10, 1_000_000, 100_000)]));
    }

    [Theory]
    [InlineData(10, 1_000_000, 100_005, null)]           // lệch làm tròn nhỏ: được
    [InlineData(10, 1_000_000, 120_000, "lệch nhiều")]
    [InlineData(7, 1_000_000, 70_000, "không hợp lệ")]
    [InlineData(0, 1_000_000, 1_000, "không có tiền thuế")]
    [InlineData(10, 1_000_000, -1, "âm")]
    public void Kiem_thue(decimal rate, decimal net, decimal vat, string? error)
    {
        var r = InvoiceReceipts.Check("MH1", net, [new(rate, net, vat)]);
        if (error is null) Assert.Null(r);
        else Assert.Contains(error, r);
    }
}
