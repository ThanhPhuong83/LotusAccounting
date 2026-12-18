namespace ScarletSails.Erp.Api.Domain;

/// <summary>Giới hạn một biểu đồ kiểm soát: biểu đồ vị trí (X̄ / giá trị đơn lẻ / p) và biểu đồ độ phân tán (R / s / độ rộng di động).</summary>
public sealed record SpcLimits(double Center, double? Ucl, double? Lcl, double? DispCenter, double? DispUcl, double? DispLcl, double? Sigma);

/// <summary>Năng lực quá trình của dữ liệu đang xem: σ trong nhóm (từ R̄, s̄ hoặc MR̄) cho Cp, Cpk; σ tổng (độ lệch chuẩn mẫu mọi giá trị) cho Pp, Ppk.</summary>
public sealed record SpcCapability(double Mean, double SigmaWithin, double SigmaOverall, double? Cp, double? Cpk, double? Pp, double? Ppk, int Values, int OutOfSpec);

/// <summary>
/// Biểu đồ kiểm soát Shewhart, trường hợp không có giá trị chuẩn cho trước: giới hạn tính từ dữ liệu, ±3σ (TCVN 9945-2:2013 / ISO 7870-2).
/// Cỡ nhóm con n = 1: giá trị đơn lẻ – độ rộng di động (I-MR); 2–10: X̄-R; 11–25: X̄-s. Tỷ lệ đơn vị không phù hợp: biểu đồ p, giới hạn theo cỡ mẫu từng lô.
/// Số khuyết tật (294): biểu đồ c (số khuyết tật của mẫu, cỡ mẫu không đổi), u (số khuyết tật trên một đơn vị kiểm, giới hạn theo số đơn vị kiểm từng lô).
/// Tỷ lệ hỏng công đoạn (295): biểu đồ p, nhóm con = trung tâm công việc × ngày báo cáo.
/// </summary>
public static class Spc
{
    // Hằng số biểu đồ kiểm soát, n = 2…10 (chỉ số mảng = n).
    private static readonly double[] D2 = [0, 0, 1.128, 1.693, 2.059, 2.326, 2.534, 2.704, 2.847, 2.970, 3.078];
    private static readonly double[] A2 = [0, 0, 1.880, 1.023, 0.729, 0.577, 0.483, 0.419, 0.373, 0.337, 0.308];
    private static readonly double[] D3 = [0, 0, 0, 0, 0, 0, 0, 0.076, 0.136, 0.184, 0.223];
    private static readonly double[] D4 = [0, 0, 3.267, 2.574, 2.282, 2.114, 2.004, 1.924, 1.864, 1.816, 1.777];

    public static readonly int[] AllTests = [1, 2, 3, 4, 5, 6, 7, 8];

    /// <summary>Phép kiểm bật sẵn khi chưa chốt giới hạn và khi chốt không chọn: 1, 2, 5, 6 (người dùng chọn, 17/12/2026).</summary>
    public static readonly int[] DefaultTests = [1, 2, 5, 6];

    public static string TestName(int t) => t switch
    {
        1 => "1 điểm nằm ngoài giới hạn kiểm soát (quá 3σ)",
        2 => "9 điểm liên tiếp cùng một phía đường tâm",
        3 => "6 điểm liên tiếp cùng tăng hoặc cùng giảm",
        4 => "14 điểm liên tiếp lên xuống xen kẽ",
        5 => "2 trong 3 điểm liên tiếp quá 2σ, cùng phía",
        6 => "4 trong 5 điểm liên tiếp quá 1σ, cùng phía",
        7 => "15 điểm liên tiếp trong khoảng ±1σ",
        8 => "8 điểm liên tiếp quá 1σ, phía nào cũng được",
        _ => t.ToString(),
    };

    public static string ChartFor(int n) => n <= 1 ? "i_mr" : n <= 10 ? "xbar_r" : "xbar_s";

    public static string ChartName(string chart) => chart switch
    {
        "i_mr" => "Giá trị đơn lẻ – độ rộng di động (I-MR)",
        "xbar_r" => "Trung bình – độ rộng (X̄-R)",
        "xbar_s" => "Trung bình – độ lệch chuẩn (X̄-s)",
        "p" => "Tỷ lệ đơn vị không phù hợp (p)",
        "c" => "Số khuyết tật (c)",
        "u" => "Số khuyết tật trên một đơn vị (u)",
        _ => chart,
    };

    /// <summary>Biểu đồ thuộc tính: p, c, u — chỉ lưu đường tâm, giới hạn tính theo cỡ mẫu của từng lô.</summary>
    public static bool IsAttribute(string chart) => chart is "p" or "c" or "u";

    /// <summary>Khoá nhóm con của biểu đồ tỷ lệ hỏng công đoạn (295): D + ngày (yyyyMMdd) — trong một trung tâm mỗi ngày một nhóm con.</summary>
    public static string DayKey(DateTime d) => "D" + d.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture);

    public static double D2Of(int n) => n is >= 2 and <= 10 ? D2[n] : throw new ArgumentOutOfRangeException(nameof(n));

    /// <summary>c4 = √(2/(n−1))·Γ(n/2)/Γ((n−1)/2); tỷ số Γ tính đúng bằng truy hồi g(n+1) = ((n−1)/2)/g(n), g(2) = 1/√π.</summary>
    public static double C4(int n)
    {
        if (n < 2) throw new ArgumentOutOfRangeException(nameof(n));
        var g = 1 / Math.Sqrt(Math.PI);
        for (var k = 2; k < n; k++) g = ((k - 1) / 2.0) / g;
        return Math.Sqrt(2.0 / (n - 1)) * g;
    }

    public static double Mean(IReadOnlyList<double> xs) => xs.Average();
    public static double Range(IReadOnlyList<double> xs) => xs.Max() - xs.Min();

    /// <summary>Độ lệch chuẩn mẫu (chia n − 1).</summary>
    public static double StdDev(IReadOnlyList<double> xs)
    {
        if (xs.Count < 2) return 0;
        var m = xs.Average();
        return Math.Sqrt(xs.Sum(x => (x - m) * (x - m)) / (xs.Count - 1));
    }

    /// <summary>
    /// I-MR: X̄ ± 3·MR̄/d2 (d2 = 1,128), MR: UCL = D4·MR̄ (3,267), LCL = 0, σ = MR̄/1,128. Giá trị null = nhóm con bị loại khỏi tính giới hạn;
    /// độ rộng di động chỉ lấy giữa hai điểm liền nhau cùng được tính. Cần ít nhất một độ rộng di động.
    /// </summary>
    public static SpcLimits? IndividualsLimits(IReadOnlyList<double?> xs)
    {
        var used = xs.OfType<double>().ToList();
        var mrs = new List<double>();
        for (var i = 1; i < xs.Count; i++)
            if (xs[i] is double a && xs[i - 1] is double b) mrs.Add(Math.Abs(a - b));
        if (used.Count < 2 || mrs.Count == 0) return null;
        var mean = used.Average();
        var mr = mrs.Average();
        var sigma = mr / D2[2];
        return new SpcLimits(mean, mean + 3 * sigma, mean - 3 * sigma, mr, D4[2] * mr, 0, sigma);
    }

    /// <summary>X̄-R (n 2–10): X̿ ± A2·R̄; R: D4·R̄ / D3·R̄; σ = R̄/d2. X̄-s (n 11–25): X̿ ± A3·s̄; s: B4·s̄ / B3·s̄; σ = s̄/c4. Cần ít nhất 2 nhóm con.</summary>
    public static SpcLimits? SubgroupLimits(IReadOnlyList<IReadOnlyList<double>> groups, int n)
    {
        if (n < 2 || groups.Count < 2 || groups.Any(g => g.Count != n)) return null;
        var xbar = groups.Average(g => g.Average());
        if (n <= 10)
        {
            var r = groups.Average(g => Range(g));
            return new SpcLimits(xbar, xbar + A2[n] * r, xbar - A2[n] * r, r, D4[n] * r, D3[n] * r, r / D2[n]);
        }
        var s = groups.Average(g => StdDev(g));
        var c4 = C4(n);
        var a3 = 3 / (c4 * Math.Sqrt(n));
        var k = 3 * Math.Sqrt(1 - c4 * c4) / c4;
        return new SpcLimits(xbar, xbar + a3 * s, xbar - a3 * s, s, (1 + k) * s, Math.Max(0, 1 - k) * s, s / c4);
    }

    /// <summary>p̄ = tổng số đơn vị không phù hợp / tổng cỡ mẫu (số lẻ được: báo cáo công đoạn theo kg, m… — 295).</summary>
    public static double? PBar(IReadOnlyList<(double Defectives, double Sample)> lots)
    {
        var n = lots.Sum(l => l.Sample);
        return n > 0 ? lots.Sum(l => l.Defectives) / n : null;
    }

    /// <summary>Giới hạn biểu đồ p cho lô cỡ mẫu n: p̄ ± 3√(p̄(1−p̄)/n), LCL âm thì lấy 0 (không có giới hạn dưới), UCL không quá 1.</summary>
    public static (double Ucl, double Lcl, double Sigma) PLimits(double pbar, double n)
    {
        var sigma = Math.Sqrt(pbar * (1 - pbar) / n);
        return (Math.Min(1, pbar + 3 * sigma), Math.Max(0, pbar - 3 * sigma), sigma);
    }

    /// <summary>c̄ = tổng số khuyết tật / số nhóm con; ū = tổng số khuyết tật / tổng số đơn vị kiểm.</summary>
    public static double? CBar(IReadOnlyList<(int Count, double Units)> lots) => lots.Count > 0 ? lots.Average(l => (double)l.Count) : null;
    public static double? UBar(IReadOnlyList<(int Count, double Units)> lots)
    {
        var n = lots.Sum(l => l.Units);
        return n > 0 ? lots.Sum(l => l.Count) / n : null;
    }

    /// <summary>Biểu đồ c: c̄ ± 3√c̄, LCL âm thì lấy 0 (không có giới hạn dưới); σ = √c̄.</summary>
    public static (double Ucl, double Lcl, double Sigma) CLimits(double cbar)
    {
        var sigma = Math.Sqrt(cbar);
        return (cbar + 3 * sigma, Math.Max(0, cbar - 3 * sigma), sigma);
    }

    /// <summary>Biểu đồ u cho lô có n đơn vị kiểm: ū ± 3√(ū/n), LCL âm thì lấy 0; σ = √(ū/n).</summary>
    public static (double Ucl, double Lcl, double Sigma) ULimits(double ubar, double n)
    {
        var sigma = Math.Sqrt(ubar / n);
        return (ubar + 3 * sigma, Math.Max(0, ubar - 3 * sigma), sigma);
    }

    /// <summary>
    /// Các phép kiểm nguyên nhân đặc biệt trên biểu đồ vị trí, tính theo vùng σ của từng điểm (đường tâm, σ có thể khác nhau giữa các điểm — biểu đồ p,
    /// hoặc khi đổi bộ giới hạn đã chốt). Đánh dấu ở điểm hoàn tất dạng; phép 5, 6 yêu cầu chính điểm đó quá 2σ / 1σ.
    /// </summary>
    public static List<int>[] RunTests(IReadOnlyList<(double X, double Center, double Sigma)> pts, IReadOnlyCollection<int> tests)
    {
        var res = new List<int>[pts.Count];
        var z = pts.Select(p => p.Sigma > 0 ? (p.X - p.Center) / p.Sigma : p.X == p.Center ? 0 : double.PositiveInfinity * Math.Sign(p.X - p.Center)).ToArray();
        for (var i = 0; i < pts.Count; i++)
        {
            var hit = new List<int>();
            bool Last(int k, Func<int, bool> f) => i + 1 >= k && Enumerable.Range(i - k + 1, k).All(f);
            int CountLast(int k, Func<int, bool> f) => Enumerable.Range(Math.Max(0, i - k + 1), Math.Min(k, i + 1)).Count(f);
            if (tests.Contains(1) && Math.Abs(z[i]) > 3) hit.Add(1);
            if (tests.Contains(2) && (Last(9, j => z[j] > 0) || Last(9, j => z[j] < 0))) hit.Add(2);
            if (tests.Contains(3) && i >= 5 &&
                (Enumerable.Range(i - 4, 5).All(j => pts[j].X > pts[j - 1].X) || Enumerable.Range(i - 4, 5).All(j => pts[j].X < pts[j - 1].X))) hit.Add(3);
            if (tests.Contains(4) && i >= 13 && Enumerable.Range(i - 12, 13).All(j =>
                {
                    var a = pts[j].X - pts[j - 1].X;
                    var b = j == i - 12 ? -a : pts[j - 1].X - pts[j - 2].X;
                    return a != 0 && b != 0 && Math.Sign(a) != Math.Sign(b);
                })) hit.Add(4);
            if (tests.Contains(5) && ((z[i] > 2 && CountLast(3, j => z[j] > 2) >= 2) || (z[i] < -2 && CountLast(3, j => z[j] < -2) >= 2))) hit.Add(5);
            if (tests.Contains(6) && ((z[i] > 1 && CountLast(5, j => z[j] > 1) >= 4) || (z[i] < -1 && CountLast(5, j => z[j] < -1) >= 4))) hit.Add(6);
            if (tests.Contains(7) && Last(15, j => Math.Abs(z[j]) < 1)) hit.Add(7);
            if (tests.Contains(8) && Last(8, j => Math.Abs(z[j]) > 1)) hit.Add(8);
            res[i] = hit;
        }
        return res;
    }

    /// <summary>Biểu đồ độ phân tán: chỉ phép kiểm 1 (vượt UCL, hoặc dưới LCL khi LCL &gt; 0).</summary>
    public static bool DispersionOut(double x, double ucl, double lcl) => x > ucl + 1e-12 || (lcl > 0 && x < lcl - 1e-12);

    /// <summary>Cp = (USL−LSL)/6σ trong nhóm; Cpk = min((USL−μ)/3σ, (μ−LSL)/3σ) — một phía thì chỉ phía có giới hạn; Pp, Ppk tương tự với σ tổng.</summary>
    public static SpcCapability? Capability(IReadOnlyList<double> values, double sigmaWithin, double? lsl, double? usl)
    {
        if (values.Count < 2 || (lsl is null && usl is null)) return null;
        var mean = values.Average();
        var overall = StdDev(values);
        double? Idx(double s, bool k)
        {
            if (s <= 0) return null;
            if (!k) return lsl is double lo && usl is double hi ? (hi - lo) / (6 * s) : null;
            var sides = new List<double>();
            if (usl is double u) sides.Add((u - mean) / (3 * s));
            if (lsl is double l) sides.Add((mean - l) / (3 * s));
            return sides.Min();
        }
        var outOfSpec = values.Count(v => (lsl is double l && v < l) || (usl is double u && v > u));
        return new SpcCapability(mean, sigmaWithin, overall, Idx(sigmaWithin, false), Idx(sigmaWithin, true), Idx(overall, false), Idx(overall, true), values.Count, outOfSpec);
    }
}
