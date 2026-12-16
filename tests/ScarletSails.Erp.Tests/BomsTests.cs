using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Tests;

public class BomsTests
{
    private static DateTime D(int m, int d) => new(2026, m, d);

    [Fact]
    public void Ngay_bat_dau_cua_ban_moi()
    {
        Assert.Null(Boms.Start(null, false, null));
        Assert.Null(Boms.Start(null, true, null));                       // sửa bản đang dùng từ đầu
        Assert.Equal(D(3, 1), Boms.Start(null, true, D(3, 1)));          // sửa bản đang dùng
        Assert.Equal(D(3, 1), Boms.Start(D(3, 1), true, D(3, 1)));
        Assert.Equal(D(4, 1), Boms.Start(D(4, 1), true, null));
        Assert.Equal(D(2, 1), Boms.Start(D(2, 1), false, null));         // chưa có bản đang dùng: ngày nào cũng được
        Assert.Contains("sau 01/03/2026", Assert.Throws<ErpException>(() => Boms.Start(D(2, 15), true, D(3, 1))).Message);
    }

    [Fact]
    public void Lap_vong_neu_duong_di()
    {
        (int, int)[] edges = [(2, 3), (3, 4), (5, 1), (1, 9)];
        Assert.Null(Boms.Cycle(1, [2, 9], edges));                       // 5 dùng 1, 1 dùng 2: không vòng; dòng cũ của chính 1 bị bỏ qua
        Assert.Equal([4, 2, 3, 4], Boms.Cycle(4, [9, 2], edges)!);
        Assert.Equal([1, 5, 1], Boms.Cycle(1, [5], edges)!);
    }

    [Fact]
    public void Cay_cong_tien_tu_la_len_goc()
    {
        // 1 bàn = 1 mặt bàn (3 ván × 100 + 2 keo × 10) + 8 vít × 5
        BomEdge[] root = [new(1, 2, 1), new(1, 5, 8)];
        BomEdge[] edges = [.. root, new(2, 3, 3), new(2, 4, 2)];
        var t = Boms.Tree(1, root, edges, new Dictionary<int, decimal> { [2] = 999, [3] = 100, [4] = 10, [5] = 5 });
        Assert.Equal([(1, 2, 1m, 320m), (2, 3, 3m, 300m), (2, 4, 2m, 20m), (1, 5, 8m, 40m)], t.Select(n => (n.Level, n.ItemId, n.PerRoot, n.Amount)));
        Assert.True(t[0].HasBom && !t[1].HasBom);
        // Dữ liệu vòng: dừng, không treo.
        Assert.Equal(2, Boms.Tree(1, [new(1, 2, 1)], [new(1, 2, 1), new(2, 1, 1)], new Dictionary<int, decimal>()).Count);
    }

    [Fact]
    public void Noi_dung_nhan_qua_cac_cap()
    {
        BomEdge[] edges = [new(1, 2, 2), new(2, 3, 1.5m), new(6, 3, 4)];
        Assert.Equal([(1, 2, 3, 1.5m), (2, 1, 2, 3m), (1, 6, 3, 4m)], Boms.WhereUsed(3, edges).Select(u => (u.Level, u.ProductId, u.ViaId, u.PerUnit)));
        Assert.Empty(Boms.WhereUsed(1, edges));
    }

    [Fact]
    public void Hoach_dinh_dung_dinh_muc_hieu_luc_ngay_bat_dau_san_xuat()
    {
        var items = new Dictionary<int, MrpItem> { [1] = new(1, "SP", 0, 0, 2, 0, 0, true), [2] = new(2, "VT", 0, 0, 0, 0, 0, false) };
        MrpBom[] bom = [new(1, 2, 2, null, D(6, 10)), new(1, 2, 3, D(6, 11), null)];
        var r = Mrp.Run(D(6, 1), D(6, 30), "day", items, bom, [new(1, D(6, 12), 10, "SO", "a"), new(1, D(6, 13), 10, "SO", "b")], []);
        // Cần 12/06, bắt đầu 10/06: bản cũ 2; cần 13/06, bắt đầu 11/06: bản mới 3.
        Assert.Equal([(D(6, 10), 20m), (D(6, 11), 30m)], r.Orders.Where(o => o.ItemId == 2).Select(o => (o.NeedDate, o.Quantity)));
    }

    // Áo 100 cái: vải A 2,5 m / cái.
    private static readonly OrderLineQty[] Line = [new(1, 9, 100, 0)];
    private static readonly OrderNorm[] Norm = [new(1, 2, 2.5m)];

    [Fact]
    public void Vat_tu_thay_quy_ve_vat_tu_chinh()
    {
        // 200 m A + 55 m B, 1 m A = 1,1 m B: đủ định mức 250.
        var m = ProductionOrders.Materials(Line, Norm, new Dictionary<int, decimal> { [2] = 200, [3] = 55 }, [new(2, 3, 1.1m, 1, 55)]).ToDictionary(x => x.MaterialId);
        Assert.Equal((50m, 0m, 250m), (m[2].Covered, m[2].ToIssue, m[2].OverNorm));
        Assert.Equal((55m, 0m, 0m), (m[3].Replacing, m[3].ToIssue, m[3].OverNorm));
        // Không khai vật tư thay: như trước, A thiếu 50, B ngoài định mức.
        m = ProductionOrders.Materials(Line, Norm, new Dictionary<int, decimal> { [2] = 200, [3] = 55 }).ToDictionary(x => x.MaterialId);
        Assert.Equal((50m, 55m), (m[2].ToIssue, m[3].OverNorm));
        // Xuất thay ngoài thời gian cho phép: không quy đổi.
        Assert.Equal(50, ProductionOrders.Materials(Line, Norm, new Dictionary<int, decimal> { [2] = 200, [3] = 55 }, [new(2, 3, 1.1m, 1, 0)]).First(x => x.MaterialId == 2).ToIssue);
        // Xuất thay quá tay: phần dư hiện là vượt của vật tư chính.
        m = ProductionOrders.Materials([Line[0] with { Completed = 100 }], Norm, new Dictionary<int, decimal> { [2] = 200, [3] = 66 }, [new(2, 3, 1.1m, 1, 66)]).ToDictionary(x => x.MaterialId);
        Assert.Equal((10m, 0m), (m[2].OverNorm, m[3].OverNorm));
    }

    [Fact]
    public void Vat_tu_thay_cung_co_dinh_muc_rieng()
    {
        // B tự cần 30, đã xuất 85: chỉ 55 vượt mới là thay cho A.
        OrderNorm[] n = [.. Norm, new(1, 3, 0.3m)];
        var m = ProductionOrders.Materials(Line, n, new Dictionary<int, decimal> { [2] = 200, [3] = 85 }, [new(2, 3, 1.1m, 1, 85)]).ToDictionary(x => x.MaterialId);
        Assert.Equal((0m, 0m, 55m), (m[2].ToIssue, m[3].ToIssue, m[3].Replacing));
        // Một vật tư thay cho hai vật tư: bù đủ vật tư ưu tiên trước.
        var r = ProductionOrders.Replacements(new Dictionary<int, decimal> { [2] = 10, [4] = 10 }, new Dictionary<int, decimal> { [3] = 15 }, [new(2, 3, 1, 2, 15), new(4, 3, 1, 1, 15)]);
        Assert.Equal((10m, 5m), (r[(4, 3)], r[(2, 3)]));
    }

    [Fact]
    public void Hao_co_dinh_moi_lenh()
    {
        OrderNorm[] n = [new(1, 2, 2.5m, 8)];
        var none = new Dictionary<int, decimal>();
        Assert.Equal((258m, 0m), ProductionOrders.Materials(Line, n, none).Select(m => (m.NormPlanned, m.NormCompleted)).Single());
        Assert.Equal(108, ProductionOrders.Materials([Line[0] with { Completed = 40 }], n, none).Single().NormCompleted);
        var items = new Dictionary<int, MrpItem> { [1] = new(1, "SP", 0, 0, 0, 0, 0, true), [2] = new(2, "VT", 0, 0, 0, 0, 0, false) };
        var r = Mrp.Run(D(6, 1), D(6, 30), "day", items, [new(1, 2, 2, null, null, 5)], [new(1, D(6, 12), 10, "SO", "a"), new(1, D(6, 13), 10, "SO", "b")], []);
        Assert.Equal([25m, 25m], r.Orders.Where(o => o.ItemId == 2).Select(o => o.Quantity));
    }

    [Fact]
    public void Goi_y_xuat_khi_thieu()
    {
        Assert.Equal((250m, 0), (ProductionOrders.Suggest(250, 300, [(3, 1.1m, 500)]).Main, ProductionOrders.Suggest(250, 300, [(3, 1.1m, 500)]).Substitutes.Count));
        var s = ProductionOrders.Suggest(250, 200, [(3, 1.1m, 500)]);
        Assert.Equal(200, s.Main); Assert.Equal([(3, 55m)], s.Substitutes);
        // B chỉ còn 22 (thay được 20), phần còn lại lấy C; hết mà vẫn thiếu thì để thiếu.
        Assert.Equal([(3, 22m), (4, 30m)], ProductionOrders.Suggest(250, 200, [(3, 1.1m, 22), (4, 1, 90)]).Substitutes);
        Assert.Equal([(3, 22m)], ProductionOrders.Suggest(250, 200, [(3, 1.1m, 22), (4, 1, 0)]).Substitutes);
        Assert.Equal(0, ProductionOrders.Suggest(10, -5, []).Main);
    }
}
