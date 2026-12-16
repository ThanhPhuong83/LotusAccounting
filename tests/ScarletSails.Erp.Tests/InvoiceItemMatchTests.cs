using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

/// <summary>Dò mã hàng cho dòng hoá đơn mua đọc từ tệp (246).</summary>
public class InvoiceItemMatchTests
{
    private static readonly Dictionary<string, int> NoMaps = [];
    private static readonly InvoiceItemMatch M = new([
        new(1, "BAN01", "Bàn gỗ", "goods"), new(2, "GHE01", "Ghế xoay", "goods"), new(3, "X1", "Trùng tên", "goods"), new(4, "X2", "TRUNG TEN", "goods")]);

    [Fact]
    public void Ma_hang_khong_phan_biet_hoa_thuong() => Assert.Equal((1, "code"), Of(M.Auto(" ban01 ", "khác", NoMaps)));

    [Fact]
    public void Ten_hang_bo_dau() => Assert.Equal((2, "name"), Of(M.Auto("NCC-9", "GHE  XOAY", NoMaps)));

    [Fact]
    public void Trung_ten_nhieu_mat_hang_thi_cho_chon() => Assert.Null(M.Auto(null, "Trùng tên", NoMaps).Item);

    [Fact]
    public void Bang_ghep_ma_truoc_ma_hang_va_ten() => Assert.Equal((2, "remembered"), Of(M.Auto("BAN01", "Bàn gỗ", new Dictionary<string, int> { ["ban go"] = 2 })));

    [Fact]
    public void Bang_ghep_tro_mat_hang_ngung_dung_thi_do_tiep() => Assert.Equal((1, "code"), Of(M.Auto("BAN01", "Bàn gỗ", new Dictionary<string, int> { ["ban go"] = 99 })));

    [Fact]
    public void Nguoi_dung_chon_rieng_hoac_bo_ma_tu_ghep()
    {
        Assert.Equal((2, "chosen"), Of(M.Resolve(2, "BAN01", "Bàn gỗ", NoMaps)));
        Assert.Null(M.Resolve(0, "BAN01", "Bàn gỗ", NoMaps).Item);
        Assert.Equal((1, "code"), Of(M.Resolve(null, "BAN01", "Bàn gỗ", NoMaps)));
        Assert.Equal((1, "code"), Of(M.Resolve(99, "BAN01", "Bàn gỗ", NoMaps)));   // mã đã chọn ngừng dùng
    }

    [Fact]
    public void Ten_trong_khong_ghep() => Assert.Null(new InvoiceItemMatch([new(1, "A", "???", "goods")]).Auto(null, "", NoMaps).Item);

    private static (int?, string?) Of(InvoiceItemMatch.Hit h) => (h.Item?.Id, h.By);
}
