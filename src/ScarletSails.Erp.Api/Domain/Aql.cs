namespace ScarletSails.Erp.Api.Domain;

/// <summary>Phương án lấy mẫu một lần: chữ mã, cỡ mẫu, số chấp nhận Ac, số loại bỏ Re; kiểm 100% khi cỡ mẫu không nhỏ hơn cỡ lô.</summary>
public sealed record AqlPlan(char Letter, int SampleSize, int? Ac, int? Re, bool Full);

/// <summary>Một lô đã kết luận (theo thứ tự thời gian) hoặc một quyết định của người có thẩm quyền, để tính mức độ kiểm.</summary>
public sealed record AqlEvent(DateTime At, string? Severity = null, bool? Accepted = null, bool? AcceptedTighter = null, int? Ac = null, string? Decision = null);

/// <summary>Mức độ kiểm hiện tại: thường / ngặt / giảm, điểm chuyển đổi, đủ điều kiện kiểm giảm, ngừng kiểm.</summary>
public sealed record AqlState(string Severity, int SwitchingScore, bool EligibleReduced, bool Discontinued, int TightenedAccepted, int TightenedRejected, IReadOnlyList<bool> RecentNormal);

/// <summary>
/// Lấy mẫu định tính theo TCVN 7790-1:2007 (tương đương ISO 2859-1:1999): bảng 1 chữ mã cỡ mẫu; bảng 2-A, 2-B, 2-C phương án lấy mẫu một lần kiểm thường,
/// ngặt, giảm (AQL theo % đơn vị không phù hợp, 0,010–10); quy tắc chuyển đổi mục 9. Các bảng 2 có cấu trúc theo đường chéo: với hàng chữ mã thứ i và cột AQL
/// thứ j, ô phụ thuộc i + j; mũi tên đi tới phương án đầu tiên theo chiều mũi tên, ra khỏi bảng thì đi chiều ngược lại từ ô ban đầu.
/// </summary>
public static class Aql
{
    public static readonly decimal[] Aqls = [0.010m, 0.015m, 0.025m, 0.040m, 0.065m, 0.10m, 0.15m, 0.25m, 0.40m, 0.65m, 1.0m, 1.5m, 2.5m, 4.0m, 6.5m, 10m];
    public static readonly string[] Levels = ["S-1", "S-2", "S-3", "S-4", "I", "II", "III"];
    private const string Letters = "ABCDEFGHJKLMNPQRS";
    private static readonly int[] NormalN = [2, 3, 5, 8, 13, 20, 32, 50, 80, 125, 200, 315, 500, 800, 1250, 2000, 3150];
    private static readonly int[] ReducedN = [2, 2, 2, 3, 5, 8, 13, 20, 32, 50, 80, 125, 200, 315, 500, 800];

    // Bảng 1: cận trên cỡ lô → chữ mã theo mức S-1, S-2, S-3, S-4, I, II, III.
    private static readonly (int Max, string Codes)[] Table1 =
    [
        (8, "AAAAAAB"), (15, "AAAAABC"), (25, "AABBBCD"), (50, "ABBCCDE"), (90, "BBCCCEF"), (150, "BBCDDFG"), (280, "BCDEEGH"), (500, "BCDEFHJ"),
        (1200, "CCEFGJK"), (3200, "CDEGHKL"), (10000, "CDFGJLM"), (35000, "CDFHKMN"), (150000, "DEGJLNP"), (500000, "DEGJMPQ"), (int.MaxValue, "DEHKNQR"),
    ];

    // Dãy (Ac, Re) theo đường chéo d = i + j từ d = 17 (thường) hoặc 18 (ngặt, giảm) tới 24.
    private static readonly (int, int)[] NormalSeq = [(1, 2), (2, 3), (3, 4), (5, 6), (7, 8), (10, 11), (14, 15), (21, 22)];
    private static readonly (int, int)[] TightSeq = [(1, 2), (2, 3), (3, 4), (5, 6), (8, 9), (12, 13), (18, 19)];
    private static readonly (int, int)[] ReducedSeq = [(1, 2), (2, 3), (3, 4), (5, 6), (6, 7), (8, 9), (10, 11)];

    public static char Letter(long lotSize, string level)
    {
        var col = Array.IndexOf(Levels, level);
        if (col < 0) throw new ArgumentException("Mức kiểm không hợp lệ.", nameof(level));
        if (lotSize < 2) lotSize = 2;
        return Table1.First(r => lotSize <= r.Max).Codes[col];
    }

    /// <summary>Ô của bảng: phương án (Ac, Re), hoặc mũi tên +1 (xuống) / -1 (lên).</summary>
    private static (int Ac, int Re)? Cell(string severity, int i, int j, out int arrow)
    {
        var d = i + j;
        arrow = 0;
        switch (severity)
        {
            case "tightened":
                if (d <= 14 || d is 16 or 17) { arrow = 1; return null; }
                if (d == 15) return (0, 1);
                if (d >= 25) { arrow = -1; return null; }
                return TightSeq[d - 18];
            case "reduced":
                if (d <= 13 || d is 16 or 17) { arrow = 1; return null; }
                if (d == 14) return (0, 1);
                if (d == 15 || d >= 25) { arrow = -1; return null; }
                return ReducedSeq[d - 18];
            default:
                if (d <= 13 || d == 16) { arrow = 1; return null; }
                if (d == 14) return (0, 1);
                if (d == 15 || d >= 25) { arrow = -1; return null; }
                return NormalSeq[d - 17];
        }
    }

    public static AqlPlan Plan(long lotSize, string level, decimal aql, string severity)
    {
        var j = Array.IndexOf(Aqls, aql);
        if (j < 0) throw new ArgumentException("AQL không có trong bảng.", nameof(aql));
        var start = Letters.IndexOf(Letter(lotSize, level));
        var last = severity == "tightened" ? 16 : 15;
        var n = severity == "reduced" ? ReducedN : NormalN;
        if (Cell(severity, start, j, out var arrow) is { } own) return Make(start, own);
        foreach (var dir in new[] { arrow, -arrow })
            for (var i = start + dir; i >= 0 && i <= last; i += dir)
                if (Cell(severity, i, j, out _) is { } p) return Make(i, p);
        throw new InvalidOperationException("Không tìm được phương án lấy mẫu.");

        AqlPlan Make(int i, (int Ac, int Re) p) => n[i] >= lotSize ? new(Letters[i], (int)lotSize, null, null, true) : new(Letters[i], n[i], p.Ac, p.Re, false);
    }

    /// <summary>AQL chặt hơn một bậc (dùng cho điểm chuyển đổi); không có thì null.</summary>
    public static decimal? Tighter(decimal aql) => Array.IndexOf(Aqls, aql) is > 0 and var k ? Aqls[k - 1] : null;

    /// <summary>
    /// Mức độ kiểm sau chuỗi lô và quyết định (mục 9 TCVN 7790-1 / ISO 2859-1:1999): bắt đầu kiểm thường; thường → ngặt khi 2 trong 5 lô liên tiếp (hoặc ít hơn) không đạt;
    /// ngặt → thường khi 5 lô liên tiếp đạt; thường → giảm khi điểm chuyển đổi ≥ 30 và người có thẩm quyền đồng ý; giảm → thường khi một lô không đạt (hoặc người có thẩm quyền
    /// quyết định); ngừng khi cộng dồn 5 lô không đạt lúc kiểm ngặt, cho kiểm lại thì bắt đầu bằng kiểm ngặt.
    /// Điểm chuyển đổi (kiểm thường): Ac ≥ 2 thì +3 nếu lô vẫn đạt với AQL chặt hơn một bậc, không thì về 0; Ac 0 hoặc 1 thì +2 nếu lô đạt, không thì về 0.
    /// </summary>
    public static AqlState Replay(IEnumerable<AqlEvent> events)
    {
        var sev = "normal"; var score = 0; var disc = false; var tAcc = 0; var tRej = 0;
        var recent = new List<bool>();
        void Normal() { sev = "normal"; score = 0; recent.Clear(); tAcc = 0; tRej = 0; }
        foreach (var e in events.OrderBy(e => e.At))
        {
            if (e.Decision is string dc)
            {
                if (dc == "reduced" && sev == "normal" && score >= 30 && !disc) { sev = "reduced"; recent.Clear(); }
                else if (dc == "normal" && !disc) Normal();
                else if (dc == "resume" && disc) { disc = false; sev = "tightened"; tAcc = 0; tRej = 0; }
                continue;
            }
            if (disc || e.Accepted is not bool ok) continue;
            switch (sev)
            {
                case "normal":
                    recent.Add(ok);
                    if (recent.Count > 5) recent.RemoveAt(0);
                    if (recent.Count(x => !x) >= 2) { sev = "tightened"; tAcc = 0; tRej = 0; score = 0; recent.Clear(); break; }
                    score = e.Ac is >= 2 ? (e.AcceptedTighter == true ? score + 3 : 0) : (ok ? score + 2 : 0);
                    break;
                case "tightened":
                    if (ok) { tAcc++; if (tAcc >= 5) Normal(); }
                    else { tAcc = 0; tRej++; if (tRej >= 5) disc = true; }
                    break;
                case "reduced":
                    if (!ok) Normal();
                    break;
            }
        }
        return new(sev, score, sev == "normal" && score >= 30 && !disc, disc, tAcc, tRej, recent.ToArray());
    }
}
