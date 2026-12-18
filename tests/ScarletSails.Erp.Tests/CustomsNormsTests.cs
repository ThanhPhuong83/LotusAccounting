using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

public class CustomsNormsTests
{
    private static readonly Dictionary<(int, int), decimal> NoWip = [];
    private static CustomsOutput Out(int id, decimal plan, decimal done, params (int M, decimal Per)[] norm) => new(id, plan, done, norm.ToDictionary(x => x.M, x => x.Per));

    [Fact]
    public void Dinh_muc_gom_hao_hut_tru_thu_hoi()
    {
        // 5.000 áo: xuất 8.500 m vải, nhập lại 500 m → 1,6 m / áo.
        var p = CustomsNorms.Compute([new(false, [Out(1, 5000, 5000, (2, 1.5m))], [new(2, 8500, 500)])], NoWip)[1];
        Assert.Equal((8000m, 0m), (p.Materials[0].Used, p.Materials[0].Wip));
        Assert.Equal(1.6m, CustomsNorms.Expand(1, new Dictionary<int, CustomsProduct> { [1] = p })[2]);
    }

    [Fact]
    public void Lenh_dang_lam_uoc_tinh_do_dang_va_so_nguoi_dung_nhap()
    {
        // Kế hoạch 100, thu được 40, đã xuất đủ 200 vật tư theo định mức 2 và 10 vật tư ngoài định mức.
        CustomsOrder[] o = [new(true, [Out(1, 100, 40, (2, 2))], [new(2, 200, 0), new(3, 10, 0)])];
        var m = CustomsNorms.Compute(o, NoWip)[1].Materials;
        Assert.Equal([(2, 120m, 80m), (3, 6m, 4m)], m.Select(x => (x.MaterialId, x.Wip, x.Used)));
        var w = CustomsNorms.Compute(o, new Dictionary<(int, int), decimal> { [(1, 2)] = 100 })[1].Materials[0];
        Assert.Equal((100m, 120m, 100m), (w.Wip, w.WipEstimated, w.Used));
        // Lệnh đã kết thúc sớm: không còn dở dang, vật tư dồn cho số đã thu được.
        Assert.Equal(200, CustomsNorms.Compute([o[0] with { Open = false }], NoWip)[1].Materials[0].Used);
    }

    [Fact]
    public void Lenh_nhieu_thanh_pham_chia_theo_dinh_muc()
    {
        // Vải: 1 → 2 × 10 = 20, 2 → 1 × 30 = 30. Chỉ chia theo kế hoạch: 10 và 30.
        var r = CustomsNorms.Compute([new(false, [Out(1, 10, 10, (5, 2)), Out(2, 30, 30, (5, 1))], [new(5, 100, 0), new(6, 8, 0)])], NoWip);
        Assert.Equal([40m, 2m], r[1].Materials.Select(m => m.Used));
        Assert.Equal([60m, 6m], r[2].Materials.Select(m => m.Used));
    }

    [Fact]
    public void Ban_thanh_pham_quy_ve_vat_tu_va_khong_treo_khi_vong()
    {
        var r = CustomsNorms.Compute([new(false, [Out(1, 10, 10)], [new(2, 10, 0), new(9, 40, 0)]), new(false, [Out(2, 20, 20)], [new(3, 30, 0), new(9, 20, 0)])], NoWip);
        Assert.Equal(new Dictionary<int, decimal> { [3] = 1.5m, [9] = 5 }, CustomsNorms.Expand(1, r));
        var loop = CustomsNorms.Compute([new(false, [Out(1, 1, 1)], [new(2, 1, 0)]), new(false, [Out(2, 1, 1)], [new(1, 1, 0)])], NoWip);
        Assert.Equal(new Dictionary<int, decimal> { [1] = 1 }, CustomsNorms.Expand(1, loop));
    }

    [Fact]
    public void Vat_tu_khach_giao_tach_khoi_vat_tu_tu_mua_va_la_la()
    {
        var s = CustomsNorms.SuppliedKey(2);
        Assert.True(CustomsNorms.IsSupplied(s));
        Assert.Equal(2, CustomsNorms.ItemOf(s));
        Assert.False(CustomsNorms.IsSupplied(2));
        // Sản phẩm 1 làm từ vật tư 2 khách giao (đơn gia công) và vật tư 2 tự mua (lệnh thường); vật tư 2 cũng là sản phẩm 2 tự làm.
        var r = CustomsNorms.Compute([
            new(false, [Out(1, 100, 100, (s, 2.1m))], [new(s, 220, 10)]),
            new(false, [Out(1, 50, 50, (2, 2))], [new(2, 105, 0)]),
            new(false, [Out(2, 10, 10)], [new(9, 10, 0)])], new Dictionary<(int, int), decimal> { [(1, s)] = 15 });
        var m = r[1].Materials.ToDictionary(x => x.MaterialId);
        Assert.Equal(195, m[s].Used);
        Assert.Equal(105, m[2].Used);
        var e = CustomsNorms.Expand(1, r);
        Assert.Equal(new Dictionary<int, decimal> { [s] = 1.3m, [9] = 0.7m }, e);   // vật tư 2 tự mua là bán thành phẩm 2 → quy ra 9; phần khách giao giữ nguyên
    }

    [Fact]
    public void Ghi_chu_theo_nguon()
    {
        Assert.Equal([(1.5m, "")], CustomsNorms.BySource(1.5m, "import", 50, false));
        Assert.Equal([(1.5m, "X")], CustomsNorms.BySource(1.5m, "domestic", 50, false));
        Assert.Equal([(1.2m, ""), (0.3m, "X")], CustomsNorms.BySource(1.5m, "mixed", 80, false));
        Assert.Equal([(null, "KXDĐM")], CustomsNorms.BySource(1.5m, "import", 50, true));
    }

    [Fact]
    public void Han_nop_ngay_thu_90() => Assert.Equal(new DateTime(2027, 3, 31), CustomsNorms.Deadline(new DateTime(2026, 12, 31)));
}
