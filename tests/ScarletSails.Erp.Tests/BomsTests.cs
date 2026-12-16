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
}
