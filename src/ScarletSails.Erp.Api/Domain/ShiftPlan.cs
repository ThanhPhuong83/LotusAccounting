namespace ScarletSails.Erp.Api.Domain;

/// <summary>Một ca của trung tâm trong một ngày (giờ Việt Nam): khoảng ca, giờ nghỉ cụ thể, hoặc số phút nghỉ chia đều khi không khai giờ nghỉ.</summary>
public sealed record ShiftWindow(string Code, Span Window, int BreakMinutes, IReadOnlyList<Span>? Breaks = null)
{
    /// <summary>Các khoảng làm được và tỷ lệ phút làm / phút đồng hồ (nghỉ không có giờ cụ thể thì chia đều cả ca).</summary>
    public IEnumerable<(Span Part, double Rate)> Parts()
    {
        if (Breaks is { Count: > 0 } bs)
        {
            var t = Window.Start;
            foreach (var b in bs.Where(b => b.End > Window.Start && b.Start < Window.End).OrderBy(b => b.Start))
            {
                if (b.Start > t) yield return (new Span(t, b.Start), 1);
                if (b.End > t) t = b.End;
            }
            if (Window.End > t) yield return (new Span(t, Window.End), 1);
            yield break;
        }
        var len = Window.Minutes;
        if (len > 0 && BreakMinutes < len) yield return (Window, (len - BreakMinutes) / len);
    }
}

/// <summary>
/// Công đoạn đưa vào xếp giờ, ca: thứ tự xếp của chuỗi (nhỏ trước), công đoạn liền trước trong chuỗi, số làn (máy) dùng, giờ máy từng ngày theo lịch ngày (269).
/// </summary>
/// <param name="RunStart">Đang chạy ở trạm (291): giờ bắt đầu lượt sớm nhất còn mở; null = chưa chạy.</param>
/// <param name="ElapsedMinutes">Phút máy đã chạy của các lượt còn mở (cộng các trạm, bỏ lúc tạm dừng) — chưa báo số nên chưa trừ vào giờ còn lại của lịch ngày.</param>
public sealed record ShiftOp(int Id, int Order, int Seq, int? Prev, int Center, int Lanes, IReadOnlyDictionary<DateTime, decimal> Days, DateTime? RunStart = null, double ElapsedMinutes = 0)
{
    public bool Running => RunStart is not null;
}

public sealed record ShiftSlot(int OpId, DateTime Start, DateTime End, string Shift, int Lanes);

/// <param name="Spill">Không xếp hết giờ trong các ngày lịch ngày đã định (thiếu ca, chờ công đoạn trước) — phần dư đã dồn sang ngày sau.</param>
/// <param name="Left">Giờ máy còn lại chưa xếp được trong khoảng xét.</param>
/// <param name="Overrun">Đang chạy ở trạm và đã chạy hết số giờ còn lại dự kiến mà chưa báo xong.</param>
public sealed record ShiftPlanned(int OpId, DateTime? Start, DateTime? End, List<ShiftSlot> Slots, bool Spill, decimal Left, bool Overrun = false);

/// <summary>
/// Xếp giờ, ca (289): lấy giờ máy từng ngày của lịch ngày, đặt vào các ca của trung tâm theo thứ tự xếp lệnh; mỗi trung tâm có số làn bằng số máy, công đoạn dùng
/// m máy chiếm m làn cùng lúc, thời gian chạy = giờ máy / (m × hiệu suất). Công đoạn sau của chuỗi không bắt đầu trước khi công đoạn trước xong. Hết ca của ngày thì
/// phần còn lại dồn sang ngày làm việc sau (đánh dấu). Trung tâm không khai ca không xếp giờ.
/// Việc đang chạy ở trạm (291) giữ máy trước các việc khác của trung tâm, không chờ công đoạn trước, giờ còn lại trừ phần đã chạy; giờ bắt đầu là giờ bắt đầu thực tế.
/// </summary>
public static class ShiftPlan
{
    private const int MaxExtraDays = 60;

    /// <param name="windows">Ca của trung tâm trong ngày (rỗng = không làm).</param>
    /// <param name="units">Số máy (làn) của trung tâm; <paramref name="efficiency"/>: hiệu suất %.</param>
    /// <param name="now">Giờ hiện tại (giờ Việt Nam): không xếp trước lúc này.</param>
    public static List<ShiftPlanned> Run(IReadOnlyList<ShiftOp> ops, Func<int, DateTime, IReadOnlyList<ShiftWindow>> windows, Func<int, int> units, Func<int, decimal> efficiency, DateTime now)
    {
        // Việc đang chạy: trừ giờ máy đã chạy (phút máy × hiệu suất) vào các ngày sớm nhất của lịch ngày.
        ops = [.. ops.Select(o => o.Running && o.ElapsedMinutes > 0 ? o with { Days = Consume(o.Days, (decimal)(o.ElapsedMinutes / 60 * (double)efficiency(o.Center) / 100)) } : o)];
        var slots = ops.ToDictionary(o => o.Id, _ => new List<ShiftSlot>());
        var end = new Dictionary<int, DateTime>();
        var carry = new Dictionary<int, double>();                                   // phút làm còn lại (theo một làn) dồn sang ngày sau
        var lastPlanned = ops.ToDictionary(o => o.Id, o => o.Days.Where(d => d.Value > 0).Select(d => d.Key.Date).DefaultIfEmpty(now.Date).Max());
        var spill = new HashSet<int>();
        var byId = ops.ToDictionary(o => o.Id);
        // Công đoạn đã xếp hết giờ (không còn giờ ở ngày sau, không còn phần dồn): công đoạn sau của chuỗi mới được bắt đầu.
        var done = ops.ToDictionary(o => o.Id, o => !o.Days.Any(d => d.Value > 0));
        double Need(ShiftOp o, decimal hours) => (double)hours * 60 / (Math.Max(1, Math.Min(o.Lanes, units(o.Center))) * Math.Max(0.01, (double)efficiency(o.Center) / 100));
        var first = ops.SelectMany(o => o.Days.Keys).Select(d => d.Date).DefaultIfEmpty(now.Date).Min();
        if (first < now.Date) first = now.Date;
        var last = ops.SelectMany(o => o.Days.Keys).Select(d => d.Date).DefaultIfEmpty(now.Date).Max();
        for (var day = first; day <= last.AddDays(MaxExtraDays) && (day <= last || carry.Count > 0); day = day.AddDays(1))
        {
            // Phút cần trong ngày: phần dồn từ trước + giờ lịch ngày (giờ trước hôm nay dồn vào hôm nay).
            var want = new Dictionary<int, double>();
            foreach (var o in ops)
            {
                var h = o.Days.Where(d => d.Key.Date == day || (day == first && d.Key.Date < first)).Sum(d => d.Value);
                var m = (h > 0 ? Need(o, h) : 0) + carry.GetValueOrDefault(o.Id);
                if (m > 0.0001) want[o.Id] = m;
            }
            carry.Clear();
            var free = new Dictionary<int, DateTime[]>();
            foreach (var id in want.Keys.OrderBy(k => byId[k].Running ? 0 : 1).ThenBy(k => byId[k].Order).ThenBy(k => byId[k].Seq).ThenBy(k => k))
            {
                var o = byId[id];
                var ws = windows(o.Center, day);
                // Công đoạn trước chưa xong hết (còn giờ ở ngày sau, ví dụ dời tay): chờ, không chạy trước. Việc đã chạy ở trạm thì theo thực tế, không chờ.
                if (ws.Count == 0 || !o.Running && o.Prev is int pw && done.TryGetValue(pw, out var pd) && !pd)
                {
                    carry[id] = want[id];
                    if (day >= lastPlanned[id]) spill.Add(id);
                    continue;
                }
                var lanesTotal = Math.Max(1, units(o.Center));
                var lanes = Math.Max(1, Math.Min(o.Lanes, lanesTotal));
                if (!free.TryGetValue(o.Center, out var fr)) free[o.Center] = fr = Enumerable.Repeat(DateTime.MinValue, lanesTotal).ToArray();
                var order = Enumerable.Range(0, lanesTotal).OrderBy(k => fr[k]).Take(lanes).ToArray();
                var start = fr[order[^1]];
                if (start < now) start = now;
                if (!o.Running && o.Prev is int p && end.TryGetValue(p, out var pe) && pe > start) start = pe;
                var left = want[id];
                var t = start;
                var before = slots[id].Count;
                foreach (var w in ws)
                    foreach (var (part, rate) in w.Parts())
                    {
                        if (left <= 0.0001 || part.End <= t) continue;
                        var s = part.Start > t ? part.Start : t;
                        var wall = (part.End - s).TotalMinutes;
                        var take = Math.Min(left, wall * rate);
                        if (take <= 0) continue;
                        var e = s.AddMinutes(take / rate);
                        slots[id].Add(new ShiftSlot(id, s, e, w.Code, lanes));
                        left -= take;
                        t = e;
                    }
                if (slots[id].Count > before) foreach (var k in order) fr[k] = t > fr[k] ? t : fr[k];
                if (slots[id].Count > 0) end[id] = slots[id][^1].End;
                if (left > 0.0001) carry[id] = left;
                if (day > lastPlanned[id] && want[id] > 0.0001) spill.Add(id);
                done[id] = left <= 0.0001 && day >= lastPlanned[id];
            }
        }
        return [.. ops.Select(o =>
        {
            var s = Merge(slots[o.Id]);
            var leftMin = carry.GetValueOrDefault(o.Id);
            var leftHours = decimal.Round((decimal)(leftMin / 60 * Math.Max(1, Math.Min(o.Lanes, units(o.Center))) * (double)efficiency(o.Center) / 100), 3);
            var overrun = o.Running && !o.Days.Any(d => d.Value > 0);
            var startAt = o.RunStart is DateTime rs && (s.Count == 0 || rs < s[0].Start) ? rs : s.FirstOrDefault()?.Start;
            var endAt = s.LastOrDefault()?.End ?? (overrun ? now : null);
            return new ShiftPlanned(o.Id, startAt, endAt, s, spill.Contains(o.Id) || leftHours > 0, leftHours, overrun);
        })];
    }

    /// <summary>Trừ <paramref name="hours"/> vào các ngày theo thứ tự thời gian.</summary>
    public static Dictionary<DateTime, decimal> Consume(IReadOnlyDictionary<DateTime, decimal> days, decimal hours)
    {
        var r = new Dictionary<DateTime, decimal>();
        foreach (var (d, h) in days.OrderBy(x => x.Key))
        {
            var take = Math.Min(Math.Max(0, h), Math.Max(0, hours));
            hours -= take;
            if (h - take > 0) r[d] = h - take;
        }
        return r;
    }

    /// <summary>Gộp các đoạn liền nhau cùng ca.</summary>
    private static List<ShiftSlot> Merge(List<ShiftSlot> xs)
    {
        var r = new List<ShiftSlot>();
        foreach (var x in xs.OrderBy(x => x.Start))
            if (r.Count > 0 && r[^1].Shift == x.Shift && Math.Abs((x.Start - r[^1].End).TotalSeconds) < 1) r[^1] = r[^1] with { End = x.End };
            else r.Add(x);
        return r;
    }
}
