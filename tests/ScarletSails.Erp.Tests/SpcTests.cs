using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;
using Xunit;

namespace ScarletSails.Erp.Tests;

public class SpcTests
{
    private static void Near(double expected, double? actual, double tol = 1e-3) => Assert.True(actual is double a && Math.Abs(a - expected) <= tol, $"cần {expected}, có {actual}");

    [Fact]
    public void Chart_by_subgroup_size()
    {
        Assert.Equal("i_mr", Spc.ChartFor(1));
        Assert.Equal("xbar_r", Spc.ChartFor(2));
        Assert.Equal("xbar_r", Spc.ChartFor(10));
        Assert.Equal("xbar_s", Spc.ChartFor(11));
    }

    [Fact]
    public void C4_matches_table()
    {
        Near(0.7979, Spc.C4(2), 1e-4);
        Near(0.9400, Spc.C4(5), 1e-4);
        Near(0.9727, Spc.C4(10), 1e-4);
        Near(0.9896, Spc.C4(25), 1e-4);
        // A3 = 3/(c4·√n) và B3, B4 suy ra khớp bảng hằng số (n = 5, 6).
        Near(1.427, 3 / (Spc.C4(5) * Math.Sqrt(5)));
        var c6 = Spc.C4(6);
        Near(0.030, 1 - 3 * Math.Sqrt(1 - c6 * c6) / c6);
        Near(1.970, 1 + 3 * Math.Sqrt(1 - c6 * c6) / c6);
    }

    [Fact]
    public void Xbar_r_limits()
    {
        var l = Spc.SubgroupLimits([[1, 2, 3, 4, 5], [2, 3, 4, 5, 6]], 5)!;
        Near(3.5, l.Center);
        Near(3.5 + 0.577 * 4, l.Ucl);
        Near(3.5 - 0.577 * 4, l.Lcl);
        Near(4, l.DispCenter);
        Near(2.114 * 4, l.DispUcl);
        Near(0, l.DispLcl);
        Near(4 / 2.326, l.Sigma);
        Assert.Null(Spc.SubgroupLimits([[1, 2, 3, 4, 5]], 5));            // một nhóm con
        Assert.Null(Spc.SubgroupLimits([[1, 2, 3], [1, 2, 3, 4, 5]], 5)); // cỡ nhóm lệch
        var r7 = Spc.SubgroupLimits([[1, 2, 3, 4, 5, 6, 7], [1, 2, 3, 4, 5, 6, 8]], 7)!;
        Near(0.076 * 6.5, r7.DispLcl);
    }

    [Fact]
    public void Xbar_s_limits()
    {
        double[] a = [.. Enumerable.Range(1, 12).Select(x => (double)x)], b = [.. Enumerable.Range(3, 12).Select(x => (double)x)];
        var l = Spc.SubgroupLimits([a, b], 12)!;
        var s = Spc.StdDev(a);
        var c4 = Spc.C4(12);
        Near(7.5, l.Center);
        Near(7.5 + 3 / (c4 * Math.Sqrt(12)) * s, l.Ucl);
        Near(s, l.DispCenter);
        Near(s / c4, l.Sigma);
        Assert.True(l.DispLcl > 0);
    }

    [Fact]
    public void Individuals_limits_and_exclusion()
    {
        var l = Spc.IndividualsLimits([10, 12, 11, 13])!;
        Near(11.5, l.Center);
        Near(5.0 / 3, l.DispCenter);
        Near(11.5 + 3 * (5.0 / 3) / 1.128, l.Ucl);
        Near(3.267 * 5.0 / 3, l.DispUcl);
        // Loại điểm thứ 2: trung bình của 3 điểm còn lại, độ rộng di động chỉ giữa 11 và 13.
        var x = Spc.IndividualsLimits([10, null, 11, 13])!;
        Near(34.0 / 3, x.Center);
        Near(2, x.DispCenter);
        Assert.Null(Spc.IndividualsLimits([10, null, 11]));
    }

    [Fact]
    public void P_chart_limits()
    {
        var p = Spc.PBar([(2, 100), (4, 100)])!.Value;
        Near(0.03, p, 1e-9);
        var (ucl, lcl, sigma) = Spc.PLimits(p, 100);
        Near(Math.Sqrt(0.03 * 0.97 / 100), sigma, 1e-9);
        Near(0.03 + 3 * sigma, ucl, 1e-9);
        Assert.Equal(0, lcl);
        var big = Spc.PLimits(0.1, 1000);
        Assert.True(big.Lcl > 0);
    }

    private static List<int>[] Run(double[] xs, params int[] tests) => Spc.RunTests(xs.Select(x => (x, 0.0, 1.0)).ToList(), tests);

    [Fact]
    public void Special_cause_tests()
    {
        Assert.Equal([1], Run([0, 0.5, 3.2], 1)[2]);
        Assert.Empty(Run([0, 0.5, 3.0], 1)[2]);                                       // đúng 3σ chưa vượt
        var nine = Run([.. Enumerable.Repeat(0.5, 9)], 2);
        Assert.Empty(nine[7]); Assert.Equal([2], nine[8]);
        var up = Run([0.1, 0.2, 0.3, 0.4, 0.5, 0.6], 3);
        Assert.Empty(up[4]); Assert.Equal([3], up[5]);
        Assert.Empty(Run([0.1, 0.2, 0.3, 0.3, 0.5, 0.6], 3)[5]);                      // bằng nhau cắt chuỗi
        var alt = Run([.. Enumerable.Range(0, 14).Select(k => k % 2 == 0 ? 0.5 : -0.5)], 4);
        Assert.Empty(alt[12]); Assert.Equal([4], alt[13]);
        Assert.Equal([5], Run([2.5, 0, 2.1], 5)[2]);
        Assert.Empty(Run([2.5, 2.1, 0], 5)[2]);                                       // điểm cuối không quá 2σ
        Assert.Empty(Run([2.5, 0, -2.1], 5)[2]);                                      // khác phía
        Assert.Equal([6], Run([1.5, 1.2, 0, 1.1, 1.3], 6)[4]);
        Assert.Empty(Run([1.5, 1.2, 0, 0, 1.3], 6)[4]);
        var calm = Run([.. Enumerable.Repeat(0.2, 15)], 7);
        Assert.Empty(calm[13]); Assert.Equal([7], calm[14]);
        var wide = Run([1.5, -1.5, 1.2, -1.2, 1.5, -1.5, 1.2, -1.2], 8);
        Assert.Equal([8], wide[7]);
        // Phép kiểm không chọn thì không đánh dấu.
        Assert.Empty(Run([0, 0.5, 3.2], 2)[2]);
        // σ khác nhau từng điểm (biểu đồ p): z tính theo σ của điểm.
        Assert.Equal([1], Spc.RunTests([(0.10, 0.03, 0.02)], [1])[0]);
        Assert.Empty(Spc.RunTests([(0.08, 0.03, 0.02)], [1])[0]);
    }

    [Fact]
    public void Default_tests() => Assert.Equal([1, 2, 5, 6], Spc.DefaultTests);

    [Fact]
    public void Dispersion_out()
    {
        Assert.True(Spc.DispersionOut(9, 8.456, 0));
        Assert.False(Spc.DispersionOut(0, 8.456, 0));
        Assert.True(Spc.DispersionOut(0.1, 8, 0.5));
    }

    [Fact]
    public void Capability_indices()
    {
        double[] v = [9, 10, 11, 10, 10];
        var c = Spc.Capability(v, 0.5, 8, 13)!;
        Near(10, c.Mean);
        Near(5 / 3.0, c.Cp);
        Near(Math.Min(3 / 1.5, 2 / 1.5), c.Cpk);
        var s = Spc.StdDev(v);
        Near(5 / (6 * s), c.Pp);
        Assert.Equal(0, c.OutOfSpec);
        var one = Spc.Capability(v, 0.5, null, 13)!;                                   // một phía
        Assert.Null(one.Cp);
        Near(2, one.Cpk);
        Assert.Equal(1, Spc.Capability([7, 10, 11], 0.5, 8, 13)!.OutOfSpec);
        Assert.Null(Spc.Capability([10], 0.5, 8, 13));
    }

    [Fact]
    public void Plan_subgroup_size()
    {
        var ok = QcRules.ValidatePlan("K", "N", 1, null, [new QcCriterion("Dày", "measure", "mm", 1, 2, null, 5), new QcCriterion("Ngoại quan", "check", null, null, null, null, 5)]);
        Assert.Equal(5, ok[0].SubgroupSize);
        Assert.Equal(1, ok[1].SubgroupSize);                                           // định tính luôn 1
        Assert.Throws<ErpException>(() => QcRules.ValidatePlan("K", "N", 1, null, [new QcCriterion("Dày", "measure", "mm", 1, 2, null, 26)]));
        Assert.Throws<ErpException>(() => QcRules.ValidatePlan("K", "N", 1, null, [new QcCriterion("Dày", "measure", "mm", 1, 2, null, 0)]));
    }

    [Fact]
    public void Measure_with_subgroup()
    {
        var (m, p, vals) = QcRules.Measure("Độ dày", 3, 1.0m, 2.0m, null, [1.2m, 1.5m, 1.9m]);
        Assert.Equal(1.533333m, m);
        Assert.True(p);
        Assert.Equal(3, vals.Count);
        Assert.False(QcRules.Measure("Độ dày", 3, 1.0m, 2.0m, null, [1.2m, 1.5m, 2.1m]).Passed); // trung bình đạt nhưng một đơn vị vượt
        Assert.Throws<ErpException>(() => QcRules.Measure("Độ dày", 3, 1.0m, 2.0m, null, [1.2m, 1.5m]));
        Assert.Throws<ErpException>(() => QcRules.Measure("Độ dày", 3, 1.0m, 2.0m, 1.5m, null));
        Assert.Throws<ErpException>(() => QcRules.Measure("Độ dày", 1, 1.0m, 2.0m, null, [1.5m]));
        Assert.Throws<ErpException>(() => QcRules.Measure("Độ dày", 3, 1.0m, 2.0m, null, [1.2m, 1.5m, 1.0000001m]));
        Assert.Equal((null, null), (QcRules.Measure("Độ dày", 3, 1.0m, 2.0m, null, null) is var e ? (e.Measured, e.Passed) : default));
        Assert.Equal(1.5m, QcRules.Measure("Độ dày", 1, 1.0m, 2.0m, 1.5m, null).Measured);
    }

    // ---------------------------------------------------------------- số khuyết tật c / u (294)

    [Fact]
    public void C_chart_limits_from_average_count()
    {
        // 5 lô: 3, 5, 4, 6, 2 khuyết tật → c̄ = 4, UCL = 4 + 3·2 = 10, LCL = 4 − 6 < 0 → 0.
        var cbar = Spc.CBar([(3, 10), (5, 10), (4, 10), (6, 10), (2, 10)])!.Value;
        Assert.Equal(4, cbar, 9);
        Assert.Equal((10, 0, 2), Spc.CLimits(cbar));
        // c̄ = 16: 16 ± 12 → 28 / 4.
        Assert.Equal((28, 4, 4), Spc.CLimits(16));
        Assert.Null(Spc.CBar([]));
    }

    [Fact]
    public void U_chart_limits_depend_on_each_lot_size()
    {
        // ū = tổng khuyết tật / tổng đơn vị kiểm = (4 + 6 + 2) / (8 + 12 + 4) = 0,5.
        var ubar = Spc.UBar([(4, 8), (6, 12), (2, 4)])!.Value;
        Assert.Equal(0.5, ubar, 9);
        var (ucl8, lcl8, s8) = Spc.ULimits(ubar, 8);                            // σ = √(0,5/8) = 0,25
        Assert.Equal((1.25, 0, 0.25), (Math.Round(ucl8, 9), lcl8, Math.Round(s8, 9)));
        var (ucl50, lcl50, _) = Spc.ULimits(ubar, 50);                          // σ = 0,1 → 0,8 / 0,2
        Assert.Equal((0.8, 0.2), (Math.Round(ucl50, 9), Math.Round(lcl50, 9)));
        Assert.Null(Spc.UBar([(3, 0)]));
        Assert.True(Spc.IsAttribute("c") && Spc.IsAttribute("u") && Spc.IsAttribute("p") && !Spc.IsAttribute("i_mr"));
    }

    // ---------------------------------------------------------------- tỷ lệ hỏng công đoạn (295)

    [Fact]
    public void P_chart_from_operation_reports_accepts_fractional_quantities()
    {
        // Ngày 1: 2,5 kg hỏng + 1,5 kg làm lại / 100 kg; ngày 2: 6 / 300 → p̄ = 10 / 400 = 0,025.
        var pbar = Spc.PBar([(4.0, 100.0), (6.0, 300.0)])!.Value;
        Assert.Equal(0.025, pbar, 12);
        // Giới hạn theo cỡ mẫu từng ngày: n = 100 → σ = √(0,025·0,975/100) = √0,00024375 ≈ 0,015612494996; UCL ≈ 0,071837484988, LCL âm → 0.
        var (ucl, lcl, sigma) = Spc.PLimits(pbar, 100);
        Assert.Equal(0.015612494996, sigma, 11);
        Assert.Equal(0.071837484988, ucl, 11);
        Assert.Equal(0, lcl);
        Assert.Equal("D20261205", Spc.DayKey(new DateTime(2026, 12, 5, 13, 40, 0)));
    }
}
