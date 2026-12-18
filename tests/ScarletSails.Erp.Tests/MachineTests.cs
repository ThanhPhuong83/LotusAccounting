using ScarletSails.Erp.Api.Domain;
using ScarletSails.MachineGateway;

namespace ScarletSails.Erp.Tests;

/// <summary>Kết nối máy (277): tự ghi dừng máy từ tín hiệu, bộ thu gộp phút, bộ đếm quay vòng, hàng đợi trên đĩa.</summary>
public class MachineTests
{
    private static readonly DateTime T0 = new(2026, 12, 17, 8, 0, 0, DateTimeKind.Utc);
    private static DateTime S(double sec) => T0.AddSeconds(sec);

    [Fact]
    public void Dung_vat_duoi_nguong_khong_ghi_dung_qua_nguong_thi_ghi()
    {
        var st = new MachineRules.State(null, null, false, false);
        var (a1, since1, _, _) = MachineRules.Apply(st, [(S(0), "run"), (S(10), "stop"), (S(40), "run")], 120, S(50));
        Assert.Empty(a1);
        Assert.Null(since1);
        var (a2, _, _, last) = MachineRules.Apply(st, [(S(0), "run"), (S(10), "stop"), (S(200), "run")], 120, S(210));
        Assert.Equal([new MachineAction.AddClosed(S(10), S(200))], a2);
        Assert.Equal("run", last);
    }

    [Fact]
    public void Dang_dung_qua_nguong_mo_lan_dung_chay_lai_thi_dong()
    {
        var (a, since, lastAt, _) = MachineRules.Apply(new(null, null, false, false), [(S(0), "stop")], 120, S(130));
        Assert.Equal([new MachineAction.Open(S(0))], a);
        Assert.Equal(S(0), since);
        // Lần sau: đã có lần dừng do máy mở, máy chạy lại; tín hiệu cũ gửi lại bị bỏ qua.
        var (b, since2, _, _) = MachineRules.Apply(new(since, lastAt, true, false), [(S(0), "stop"), (S(300), "run")], 120, S(310));
        Assert.Equal([new MachineAction.CloseOpen(S(300))], b);
        Assert.Null(since2);
    }

    [Fact]
    public void Tram_da_bam_dung_may_thi_khong_tu_ghi_them()
    {
        var (a, _, _, _) = MachineRules.Apply(new(null, null, false, true), [(S(0), "stop")], 0, S(500));
        Assert.Empty(a);
    }

    [Fact]
    public void Bo_dem_quay_vong_hoac_chi_cong_phan_tang()
    {
        Assert.Equal(5m, Counter.Delta(10, 15, "rollover", ushort.MaxValue));
        Assert.Equal(10m, Counter.Delta(65530, 4, "rollover", ushort.MaxValue));
        Assert.Equal(10m, Counter.Delta(32760, 2, "rollover", 32767));
        Assert.Equal(0m, Counter.Delta(500, 3, "positive", 0));
        Assert.Equal(7m, Counter.Delta(3, 10, "positive", 0));
    }

    [Fact]
    public void Chua_nhan_tin_hieu_chay_thi_khong_coi_la_dung()
    {
        var g = new MinuteAggregator(60);
        g.Sample(S(0), 2, null, stateUnknown: true);
        g.Sample(S(20), 1, true);
        var (m, states) = g.TakeClosed(S(61));
        Assert.Equal([new StateOut(S(20), "run")], states);
        Assert.Equal(3m, m[0].Counts);
    }

    [Fact]
    public void So_cong_don_cua_bo_thu_tang_theo_so_dem()
    {
        var g = new MinuteAggregator(60) { Odometer = 1000 };
        g.Sample(S(0), 0, true);
        g.Sample(S(5), 7, true);
        g.Sample(S(9), 3, true);
        Assert.Equal(1010m, g.Odometer);
    }

    [Fact]
    public void Hang_doi_day_bo_dong_cu_hoac_moi_va_cach_ly_lo_bi_tu_choi()
    {
        var dir = Path.Combine(Path.GetTempPath(), "gwq-" + Guid.NewGuid().ToString("N"));
        try
        {
            DiskQueue.Item M(int k) => new(k, new MinuteOut(T0.AddMinutes(k), k, 60), null);
            var q = new DiskQueue(dir) { MaxItems = 3, DropOldest = true };
            q.Add([M(1), M(2)]); q.Add([M(3), M(4)]);
            Assert.Equal([2, 3, 4], q.Peek(10).Select(x => x.StationId));
            Assert.Equal(1, q.Dropped);
            var n = new DiskQueue(Path.Combine(dir, "b")) { MaxItems = 3, DropOldest = false };
            n.Add([M(1), M(2)]); n.Add([M(3), M(4)]);
            Assert.Equal([1, 2, 3], n.Peek(10).Select(x => x.StationId));
            q.Quarantine(2, "400: sai");
            Assert.Equal([4], q.Peek(10).Select(x => x.StationId));
            Assert.Equal(2, q.QuarantineCount);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Gop_phut_chia_thoi_gian_chay_qua_ranh_gioi_phut()
    {
        var g = new MinuteAggregator(60);
        g.Sample(S(30), 0, true);
        g.Sample(S(90), 12, true);
        g.Sample(S(100), 3, false);
        var (m, states) = g.TakeClosed(S(130));
        Assert.Equal([new MinuteOut(T0, 0, 30), new MinuteOut(T0.AddMinutes(1), 15, 40)], m);
        Assert.Equal([new StateOut(S(30), "run"), new StateOut(S(100), "stop")], states);
        Assert.Null(g.Current(S(130)));
    }

    [Fact]
    public void Khong_co_tin_hieu_chay_thi_dung_tinh_tu_lan_dem_cuoi()
    {
        var g = new MinuteAggregator(10);
        g.Sample(S(0), 1, null);
        g.Sample(S(5), 1, null);
        g.Sample(S(30), 0, null);
        var (_, states) = g.TakeClosed(S(61));
        Assert.Equal([new StateOut(S(0), "run"), new StateOut(S(5), "stop")], states);
    }

    [Fact]
    public void Hang_doi_tren_dia_giu_so_khi_chua_gui_duoc()
    {
        var dir = Path.Combine(Path.GetTempPath(), "gwq-" + Guid.NewGuid().ToString("N"));
        try
        {
            var q = new DiskQueue(dir);
            q.Add([new(5, new MinuteOut(T0, 3, 60), null), new(5, null, new StateOut(S(1), "stop")), new(6, new MinuteOut(T0, 1, 10), null)]);
            var again = new DiskQueue(dir);
            Assert.Equal(3, again.Count);
            Assert.Equal(5, again.Peek(2)[1].StationId);
            again.Remove(2);
            Assert.Equal([new DiskQueue.Item(6, new MinuteOut(T0, 1, 10), null)], again.Peek(10));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Chung_thu_gui_ERP_dung_ten_truong_not_after()
    {
        // ERP đọc thumbprint, subject, not_after (297): trước đây bộ thu gửi notAfter nên hạn chứng thư không về ERP.
        var json = System.Text.Json.JsonSerializer.Serialize(new OpcUaLink.CertInfo("AB12", "CN=x", new DateTime(2031, 12, 18, 0, 0, 0, DateTimeKind.Utc)), System.Text.Json.JsonSerializerOptions.Web);
        Assert.Equal("""{"thumbprint":"AB12","subject":"CN=x","not_after":"2031-12-18T00:00:00Z"}""", json);
    }
}
