namespace ScarletSails.Erp.Api.Domain;

public sealed record Span(DateTime Start, DateTime End)
{
    public double Minutes => Math.Max(0, (End - Start).TotalMinutes);
    public double Overlap(Span o) => Math.Max(0, (Min(End, o.End) - Max(Start, o.Start)).TotalMinutes);
    private static DateTime Min(DateTime a, DateTime b) => a < b ? a : b;
    private static DateTime Max(DateTime a, DateTime b) => a > b ? a : b;
}

/// <param name="Running">Khoảng máy chạy của lượt làm (đã bỏ thời gian tạm dừng).</param>
/// <param name="StdMinutes">Giờ chuẩn của số đã làm, tính bằng phút (số làm × giờ máy một sản phẩm).</param>
public sealed record OeeRun(IReadOnlyList<Span> Running, DateTime End, decimal Total, decimal Good, double StdMinutes);
public sealed record OeeDown(Span Span, bool Planned);
/// <param name="Window">Một ca của một ngày; BreakMinutes trừ khỏi thời gian có kế hoạch.</param>
/// <param name="Breaks">Giờ nghỉ có giờ cụ thể (đã đổi ra ngày giờ của ca); trống = dùng số phút nghỉ.</param>
/// <param name="Lanes">Khung làm thêm (298): số máy chạy trong khung; null = mọi máy của trung tâm.</param>
public sealed record OeeShift(Span Window, int BreakMinutes, IReadOnlyList<Span>? Breaks = null, int? Lanes = null);

/// <summary>Cộng dồn: thời gian có kế hoạch (null = chưa khai ca), chạy, chuẩn, số làm, số đạt, dừng ngoài kế hoạch (phút).</summary>
public sealed record OeeSum(double? Planned, double Run, double Std, decimal Total, decimal Good, double Unplanned)
{
    public static readonly OeeSum Zero = new(0, 0, 0, 0, 0, 0);
    public OeeSum Add(OeeSum o) => new(Planned is null || o.Planned is null ? null : Planned + o.Planned, Run + o.Run, Std + o.Std, Total + o.Total, Good + o.Good, Unplanned + o.Unplanned);
    public decimal? Availability => Planned is > 0 ? Pct(Run / Planned.Value) : null;
    /// <summary>Chạy dưới 1 phút (bấm kết thúc ngay sau bắt đầu) thì tỷ lệ không có nghĩa, bỏ trống.</summary>
    public decimal? Performance => Run >= 1 ? Pct(Std / Run) : null;
    public decimal? Quality => Total > 0 ? decimal.Round(Good * 100 / Total, 1) : null;
    public decimal? Value => Planned is > 0 && Run > 0 && Total > 0 ? decimal.Round((decimal)(Std / Planned!.Value) * Good / Total * 100, 1) : null;
    private static decimal Pct(double v) => decimal.Round((decimal)v * 100, 1);
}

/// <summary>
/// Hiệu suất thiết bị tổng thể (274), theo ISO 22400-2: khả dụng = thời gian chạy / thời gian có kế hoạch; hiệu suất = giờ chuẩn của số đã làm / thời gian chạy;
/// chất lượng = số đạt / số đã làm. Cộng dồn từng thành phần rồi mới chia, không lấy trung bình các tỷ lệ.
/// </summary>
public static class Oee
{
    /// <summary>Các ca của trung tâm trong khoảng ngày; ca qua nửa đêm kéo sang ngày sau. <paramref name="works"/>: ngày trung tâm làm việc.</summary>
    /// <param name="breaks">Giờ nghỉ của từng ca (theo mã ca); giờ nghỉ nhỏ hơn giờ bắt đầu ca qua nửa đêm thuộc ngày sau.</param>
    public static List<(DateTime Day, string Code, OeeShift Shift)> Windows(DateTime from, DateTime to, IEnumerable<(string Code, TimeSpan Start, TimeSpan End, int Break)> shifts, Func<DateTime, bool> works,
        Func<string, IEnumerable<(TimeSpan Start, TimeSpan End)>>? breaks = null)
    {
        var list = shifts.ToList();
        var r = new List<(DateTime, string, OeeShift)>();
        for (var d = from.Date; d <= to.Date; d = d.AddDays(1))
            if (works(d))
                foreach (var s in list)
                {
                    var w = new Span(d + s.Start, d + s.End + (s.End <= s.Start ? TimeSpan.FromDays(1) : TimeSpan.Zero));
                    var b = (breaks?.Invoke(s.Code) ?? []).Select(x =>
                    {
                        var start = d + x.Start + (x.Start < s.Start ? TimeSpan.FromDays(1) : TimeSpan.Zero);
                        return new Span(start, start + (x.End > x.Start ? x.End - x.Start : x.End + TimeSpan.FromDays(1) - x.Start));
                    }).ToList();
                    r.Add((d, s.Code, new OeeShift(w, s.Break, b.Count > 0 ? b : null)));
                }
        return r;
    }

    /// <summary>Phút không có kế hoạch sản xuất trong <paramref name="span"/>: giờ nghỉ có giờ cụ thể, hoặc số phút nghỉ chia đều theo độ dài ca.</summary>
    public static double BreakMinutes(OeeShift shift, Span span)
        => shift.Breaks is { Count: > 0 } b ? b.Sum(x => x.Overlap(span)) : shift.BreakMinutes * span.Overlap(shift.Window) / Math.Max(1, shift.Window.Minutes);

    /// <summary>
    /// Một ca: có kế hoạch = độ dài ca − nghỉ − dừng có kế hoạch, không nhỏ hơn thời gian chạy (làm thêm giờ); số làm tính vào ca có lúc kết thúc lượt làm.
    /// <paramref name="shift"/> null: khoảng không thuộc ca nào (chạy ngoài ca), thời gian có kế hoạch lấy bằng thời gian chạy.
    /// </summary>
    /// <param name="breaks">Giờ nghỉ có giờ cụ thể: trừ đúng khoảng đó (dừng có kế hoạch trùng giờ nghỉ không trừ hai lần); trống thì trừ <paramref name="breakMinutes"/>.</param>
    public static OeeSum Compute(Span window, int breakMinutes, bool hasShift, IReadOnlyCollection<OeeRun> runs, IReadOnlyCollection<OeeDown> downs, IReadOnlyList<Span>? breaks = null)
    {
        var run = runs.Sum(r => r.Running.Sum(s => s.Overlap(window)));
        var planned = hasShift
            ? Math.Max(run, breaks is { Count: > 0 } b
                ? window.Minutes - b.Sum(x => x.Overlap(window)) - downs.Where(d => d.Planned).Sum(d => d.Span.Overlap(window) - b.Sum(x => d.Span.Overlap(x) > 0 ? new Span(d.Span.Start > x.Start ? d.Span.Start : x.Start, d.Span.End < x.End ? d.Span.End : x.End).Overlap(window) : 0))
                : window.Minutes - breakMinutes - downs.Where(d => d.Planned).Sum(d => d.Span.Overlap(window)))
            : (double?)null;
        var ended = runs.Where(r => r.End > window.Start && r.End <= window.End).ToList();
        return new(planned, run, ended.Sum(r => r.StdMinutes), ended.Sum(r => r.Total), ended.Sum(r => r.Good), downs.Where(d => !d.Planned).Sum(d => d.Span.Overlap(window)));
    }

    /// <summary>Khoảng chạy của một lượt làm: từ lúc bắt đầu tới lúc kết thúc (hoặc bây giờ), bỏ các đoạn tạm dừng.</summary>
    public static List<Span> Running(DateTime start, DateTime end, IEnumerable<(string Kind, DateTime At)> events)
    {
        var r = new List<Span>();
        var from = (DateTime?)start;
        foreach (var e in events.OrderBy(e => e.At))
        {
            if (e.Kind == "pause" && from is DateTime f) { if (e.At > f) r.Add(new(f, Clamp(e.At, start, end))); from = null; }
            else if (e.Kind == "resume" && from is null) from = Clamp(e.At, start, end);
        }
        if (from is DateTime last && end > last) r.Add(new(last, end));
        return r;
    }

    private static DateTime Clamp(DateTime v, DateTime lo, DateTime hi) => v < lo ? lo : v > hi ? hi : v;

    /// <summary>Giờ công từng người: phần thời gian có mặt ở trạm trùng với thời gian chạy.</summary>
    public static Dictionary<int, double> LaborMinutes(IReadOnlyList<Span> running, IEnumerable<(int Worker, Span Present)> logins)
        => logins.GroupBy(l => l.Worker).ToDictionary(g => g.Key, g => g.Sum(l => running.Sum(r => r.Overlap(l.Present))));

    /// <summary>Chia số làm, số lỗi cho từng người theo giờ có mặt (275), làm tròn 3 số lẻ; phần lẻ dồn cho người cuối (theo mã) để tổng khớp.</summary>
    public static List<(int Worker, decimal Qty, decimal Defect)> Shares(IReadOnlyDictionary<int, double> minutes, decimal total, decimal defect)
    {
        var list = minutes.Where(x => x.Value > 0).OrderBy(x => x.Key).ToList();
        var sum = list.Sum(x => x.Value);
        var r = new List<(int, decimal, decimal)>();
        decimal q = 0, d = 0;
        for (var n = 0; n < list.Count; n++)
        {
            var last = n == list.Count - 1;
            var ratio = (decimal)(list[n].Value / sum);
            var qi = last ? total - q : decimal.Round(total * ratio, 3);
            var di = last ? defect - d : decimal.Round(defect * ratio, 3);
            di = Math.Min(di, qi);
            q += qi; d += di;
            r.Add((list[n].Key, qi, di));
        }
        return r;
    }
}
