using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Tests;

/// <summary>Thu hồi phụ phẩm, phế liệu và vật tư vượt mức bình thường khi tính giá thành (266).</summary>
public class MaterialExcessTests
{
    [Fact]
    public void Thu_hoi_tru_vao_nvl_tong_gia_thanh_khong_doi()
    {
        CostEntry[] costs = [new("621", 1, 1000), new("622", 1, 400), new("621", 2, 500)];
        CostPoolSpec[] pools = [new(1, "manual", 0, 0, 10, "A"), new(2, "manual", 0, 0, 10, "B")];
        // Phiếu thu hồi 120 của vụ việc 1 đã làm số dư 154 âm.
        CostEntry[] wip = [new("154", 1, -120)];
        var before = PeriodEndRules.CostPools(costs, wip, pools, true);
        var r = PeriodEndRules.CostPools(costs, wip, pools, true, recovered: [new("154", 1, 120)]);
        Assert.Equal((0m, 120m, 1280m), (r[0].WipOpen, r[0].Recovered, r[0].Total));
        Assert.Equal(before[0].Total, r[0].Total);
        Assert.Equal((0m, 500m), (r[1].Recovered, r[1].Total));
        // Giản đơn: gộp mọi vụ việc.
        Assert.Equal(1780, PeriodEndRules.CostPools(costs, wip, [new(null, "manual", 0, 0, 20)], false, recovered: [new("154", 1, 120)])[0].Total);
    }

    [Fact]
    public void Do_dang_theo_nvl_tinh_tren_nvl_da_tru_thu_hoi()
    {
        // NVL 1000 − thu hồi 100 = 900; 10 hoàn thành + 5 dở dang: dở dang 300.
        var r = PeriodEndRules.CostPools([new("621", null, 1000), new("622", null, 300)], [new("154", null, -100)], [new(null, "material", 0, 5, 10)], false, recovered: [new("154", null, 100)])[0];
        Assert.Equal((900m, 300m, 900m), (r.Material, r.WipClosing, r.Total));
        var s = CostElements.Split([0, 0, 0, 0], r.ElementCost!, 0, r.WipClosing, "material", r.Recovered);
        Assert.Equal((1000m, 100m, 300m, 600m), (s.Cost[0], s.Recovered, s.Close[0], s.Product[0]));
        Assert.Equal(r.Total, s.Product.Sum());
    }

    [Fact]
    public void Thu_hoi_lon_hon_chi_phi_thi_bao()
    {
        var e = Assert.Throws<ErpException>(() => PeriodEndRules.CostPools([new("621", null, 100)], [new("154", null, -150)], [new(null, "manual", 0, 0, 1)], false, recovered: [new("154", null, 150)]));
        Assert.Contains("thu hồi", e.Message);
    }

    [Fact]
    public void Vuot_muc_so_voi_dinh_muc_cua_so_hoan_thanh_hoac_ca_lenh()
    {
        // Lệnh 100, mỗi cái 2; xong 60, đã xuất 190.
        var m = ProductionOrders.Materials([new(1, 9, 100, 60)], [new(1, 2, 2)], new Dictionary<int, decimal> { [2] = 190 }).Single();
        Assert.Equal(0, MaterialExcess.Over(m, false, 5));      // còn làm dở: so 200
        Assert.Equal(64, MaterialExcess.Over(m, true, 5));      // đóng lệnh: so 120 × 1,05 = 126
        Assert.Equal(70, MaterialExcess.Over(m, true, 0));
        // Không có định mức: không gợi ý.
        Assert.Equal(0, MaterialExcess.Over(new OrderMaterial(3, 0, 0, 50, 0, 50), true, 0));
    }

    [Fact]
    public void Chia_phan_vuot_theo_vat_tu_da_xuat_trong_thang()
    {
        MaterialCost a = new(1, 2, "621", null, 100, 1_000_000), b = new(1, 3, "621", null, 22, 330_000);
        // Vượt 12 vật tư chính: chính còn 100 trong tháng, lấy đủ.
        Assert.Equal([(a, 12m, 120_000m)], MaterialExcess.Spread(12, [new(a, 1, 100), new(b, 1.1m, 22)]).Rows);
        // Vật tư chính chỉ xuất 5 trong tháng: phần còn lại lấy ở vật tư thay theo tỷ lệ 1,1, đơn giá của vật tư thay.
        var r = MaterialExcess.Spread(15, [new(a with { Quantity = 5, Amount = 50_000 }, 1, 100), new(b, 1.1m, 22)]);
        Assert.Equal([(5m, 50_000m), (11m, 165_000m)], r.Rows.Select(x => (x.Quantity, x.Amount)));
        Assert.Equal(0, r.Left);
        // Đã xuất và kết chuyển tháng trước: nêu phần còn lại, không gợi ý.
        Assert.Equal(7, MaterialExcess.Spread(7, []).Left);
    }

    [Fact]
    public void Gia_thanh_don_hang_khong_coi_thu_hoi_la_gia_thanh_da_ra()
    {
        JobMove[] m = [new("621", "152", 1000, 0), new("154", "152", 0, 120, true), new("154", "155", 0, 500)];
        var s = OrderCosting.Summarize(m, 0);
        Assert.Equal((880m, 500m, 380m), (s.Incurred, s.Output, s.Wip));
    }
}
