using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

/// <summary>Lấy mẫu TCVN 7790-1 / ISO 2859-1:1999: các ô đối chiếu thẳng với bảng 1, 2-A, 2-B, 2-C của tiêu chuẩn; quy tắc chuyển đổi mục 9.</summary>
public class AqlTests
{
    [Theory]
    [InlineData(8, "II", 'A')] [InlineData(9, "II", 'B')] [InlineData(500, "II", 'H')] [InlineData(1200, "II", 'J')] [InlineData(2000, "II", 'K')]
    [InlineData(10000, "II", 'L')] [InlineData(600000, "II", 'Q')] [InlineData(600000, "III", 'R')] [InlineData(1000, "S-3", 'E')] [InlineData(1000, "S-4", 'F')]
    [InlineData(5000, "I", 'J')] [InlineData(100, "S-1", 'B')]
    public void Bang_1_chu_ma(long lot, string level, char letter) => Assert.Equal(letter, Aql.Letter(lot, level));

    [Theory]
    // Bảng 2-A kiểm thường
    [InlineData(2000, "II", "0.10", "normal", 'K', 125, 0, 1)]
    [InlineData(2000, "II", "0.25", "normal", 'L', 200, 1, 2)]     // K@0,25 mũi tên xuống → L 1/2
    [InlineData(2000, "II", "1.5", "normal", 'K', 125, 5, 6)]
    [InlineData(2000, "II", "2.5", "normal", 'K', 125, 7, 8)]
    [InlineData(8, "II", "10", "normal", 'C', 5, 1, 2)]           // A@10 mũi tên xuống (biên trên) → C 1/2
    [InlineData(8, "II", "6.5", "normal", 'A', 2, 0, 1)]
    [InlineData(50000, "II", "0.040", "normal", 'M', 315, 0, 1)]   // N@0,040 mũi tên lên → M 0/1
    [InlineData(600000, "III", "1.0", "normal", 'Q', 1250, 21, 22)] // R@1,0 mũi tên lên → Q 21/22
    // Bảng 2-B kiểm ngặt
    [InlineData(2000, "II", "4.0", "tightened", 'K', 125, 8, 9)]
    [InlineData(2000, "II", "0.25", "tightened", 'M', 315, 1, 2)]  // K, L mũi tên xuống → M 1/2
    [InlineData(600000, "III", "0.015", "tightened", 'Q', 1250, 0, 1)] // R@0,015 mũi tên lên → Q 0/1
    [InlineData(600000, "III", "0.025", "tightened", 'S', 3150, 1, 2)] // R@0,025 xuống hàng S
    [InlineData(600000, "III", "0.010", "tightened", 'R', 2000, 0, 1)]
    // Bảng 2-C kiểm giảm
    [InlineData(2000, "II", "0.10", "reduced", 'K', 50, 0, 1)]
    [InlineData(2000, "II", "4.0", "reduced", 'K', 50, 6, 7)]
    [InlineData(600000, "II", "0.025", "reduced", 'N', 200, 0, 1)] // Q@0,025 xuống ra khỏi bảng → đi lên tới N 0/1
    [InlineData(600000, "III", "0.010", "reduced", 'Q', 500, 0, 1)] // R@0,010 mũi tên lên → Q 0/1
    [InlineData(10000, "II", "1.0", "reduced", 'L', 80, 3, 4)]
    public void Bang_2_phuong_an(long lot, string level, string aql, string severity, char letter, int n, int ac, int re)
    {
        var p = Aql.Plan(lot, level, decimal.Parse(aql, System.Globalization.CultureInfo.InvariantCulture), severity);
        Assert.Equal(new AqlPlan(letter, n, ac, re, false), p);
    }

    [Fact]
    public void Co_mau_khong_nho_hon_co_lo_thi_kiem_100()
    {
        var p = Aql.Plan(5, "II", 10m, "normal");
        Assert.True(p.Full);
        Assert.Equal(5, p.SampleSize);
        Assert.Null(p.Ac);
    }

    private static readonly DateTime T = new(2026, 12, 1);
    private static AqlEvent Lot(int k, bool ok, int ac = 1, bool? tighter = null) => new(T.AddDays(k), Accepted: ok, Ac: ac, AcceptedTighter: tighter);

    [Fact]
    public void Thuong_sang_ngat_khi_2_trong_5_lo_khong_dat_ngat_ve_thuong_khi_5_lo_dat()
    {
        var s = Aql.Replay([Lot(1, true), Lot(2, false), Lot(3, true), Lot(4, true), Lot(5, false)]);
        Assert.Equal("tightened", s.Severity);
        Assert.Equal("normal", Aql.Replay([Lot(1, false), Lot(2, true), Lot(3, true), Lot(4, true), Lot(5, true), Lot(6, true), Lot(7, false)]).Severity);
        var back = Aql.Replay([Lot(1, false), Lot(2, false), Lot(3, true), Lot(4, true), Lot(5, true), Lot(6, true), Lot(7, true)]);
        Assert.Equal("normal", back.Severity);
        Assert.Equal(0, back.SwitchingScore);
    }

    [Fact]
    public void Diem_chuyen_doi_va_kiem_giam_can_nguoi_co_tham_quyen()
    {
        var lots = Enumerable.Range(1, 15).Select(k => Lot(k, true)).ToList();   // Ac 0/1: +2 mỗi lô → 30
        var s = Aql.Replay(lots);
        Assert.Equal(("normal", 30, true), (s.Severity, s.SwitchingScore, s.EligibleReduced));
        var r = Aql.Replay([.. lots, new AqlEvent(T.AddDays(20), Decision: "reduced")]);
        Assert.Equal("reduced", r.Severity);
        Assert.Equal("normal", Aql.Replay([.. lots, new AqlEvent(T.AddDays(20), Decision: "reduced"), Lot(21, false)]).Severity);
        // Ac ≥ 2: chỉ cộng 3 khi lô vẫn đạt với AQL chặt hơn một bậc.
        Assert.Equal(3, Aql.Replay([Lot(1, true, 3, false), Lot(2, true, 3, true)]).SwitchingScore);
        // Chưa đủ 30 điểm thì không cho kiểm giảm.
        Assert.Equal("normal", Aql.Replay([Lot(1, true), new AqlEvent(T.AddDays(2), Decision: "reduced")]).Severity);
    }

    [Fact]
    public void Ngung_kiem_khi_5_lo_khong_dat_luc_kiem_ngat_cho_kiem_lai_bang_kiem_ngat()
    {
        var lots = new List<AqlEvent> { Lot(1, false), Lot(2, false) };
        lots.AddRange(Enumerable.Range(3, 5).Select(k => Lot(k, false)));
        var s = Aql.Replay(lots);
        Assert.True(s.Discontinued);
        var r = Aql.Replay([.. lots, new AqlEvent(T.AddDays(10), Decision: "resume")]);
        Assert.Equal(("tightened", false), (r.Severity, r.Discontinued));
    }
}
