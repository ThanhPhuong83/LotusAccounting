namespace ScarletSails.Erp.Api.Domain;

/// <summary>
/// Công đoạn chưa xong đưa vào xếp lịch. Fixed: đang làm hoặc người dùng đã dời tay, giữ nguyên ngày; Days là giờ từng ngày của công đoạn giữ nguyên (tính từ ngày xếp).
/// </summary>
public sealed record FiniteOp(int Id, int CenterId, decimal Load, int Machines, int MoveDays, bool Fixed = false, DateTime? Start = null, DateTime? End = null,
    IReadOnlyDictionary<DateTime, decimal>? Days = null);

/// <summary>Chuỗi công đoạn của một thành phẩm trong lệnh; Priority nhỏ xếp trước.</summary>
public sealed record FiniteChain(int Key, int OrderId, int Priority, DateTime OrderDate, DateTime? Due, IReadOnlyList<FiniteOp> Ops);

/// <param name="WaitDays">Số ngày công đoạn phải chờ hoặc làm cầm chừng vì trung tâm đã hết giờ.</param>
public sealed record FinitePlaced(int OpId, int CenterId, DateTime Start, DateTime End, IReadOnlyDictionary<DateTime, decimal> Days, int WaitDays, bool Fixed);

/// <param name="Overlap">Công đoạn dời tay bắt đầu trước khi công đoạn liền trước kịp xong.</param>
public sealed record FiniteResult(FiniteChain Chain, List<FinitePlaced> Ops, int LateDays, bool Overlap)
{
    public DateTime? End => Ops.Count == 0 ? null : Ops.Max(o => o.End);
}

/// <summary>
/// Xếp công đoạn vào giờ còn trống của từng trung tâm (269), theo ngày. Mỗi lệnh xếp lùi từ ngày phải xong; không đủ giờ trống thì xếp tiến từ ngày sớm nhất.
/// Lệnh xếp trước giữ chỗ trước. Khoảng chờ, ngày chuyển, chia phần ngày giữa hai công đoạn như <see cref="Routing"/>.
/// </summary>
public sealed class FiniteSchedule(DateTime today, IReadOnlyDictionary<int, WorkCalendar> calendars)
{
    private const int MaxDays = 1100;
    private const decimal Tiny = 0.001m;
    private readonly DateTime _today = today.Date;
    private readonly Dictionary<(int Center, DateTime Day), decimal> _used = [];

    public static readonly string[] Orders = ["priority,due,order", "priority,order,due", "due,priority,order", "due,order,priority", "order,priority,due", "order,due,priority"];

    /// <summary>Thứ tự xếp lệnh; lệnh không có ngày phải xong đứng sau lệnh có ngày.</summary>
    public static List<FiniteChain> Order(IEnumerable<FiniteChain> chains, string order)
    {
        IOrderedEnumerable<FiniteChain> r = chains.OrderBy(_ => 0);
        foreach (var k in order.Split(','))
            r = k switch { "priority" => r.ThenBy(c => c.Priority), "due" => r.ThenBy(c => c.Due ?? DateTime.MaxValue), _ => r.ThenBy(c => c.OrderDate) };
        return [.. r.ThenBy(c => c.OrderId).ThenBy(c => c.Key)];
    }

    public decimal Used(int center, DateTime day) => _used.GetValueOrDefault((center, day));

    private decimal Free(int center, DateTime day) => Math.Max(0, calendars[center].Capacity(day) - Used(center, day));

    public void Reserve(int center, IEnumerable<KeyValuePair<DateTime, decimal>> days, int sign = 1)
    {
        foreach (var (d, h) in days) _used[(center, d)] = Used(center, d) + sign * h;
    }

    /// <summary>Giữ chỗ cho các công đoạn giữ nguyên của mọi chuỗi, rồi xếp từng chuỗi theo thứ tự đã cho. Chuỗi không xếp được trong ba năm trả Ops rỗng.</summary>
    public List<FiniteResult> Run(IReadOnlyList<FiniteChain> chains, bool early)
    {
        foreach (var o in chains.SelectMany(c => c.Ops).Where(o => o.Fixed && o.Days is not null)) Reserve(o.CenterId, o.Days!);
        return [.. chains.Select(c => Place(c, early))];
    }

    /// <summary>Thử đổi một công đoạn của chuỗi đã xếp sang trung tâm khác: kết quả nếu đổi, không giữ chỗ.</summary>
    public FiniteResult Try(FiniteResult current, FiniteOp changed, bool early)
    {
        foreach (var o in current.Ops.Where(o => !o.Fixed)) Reserve(o.CenterId, o.Days, -1);
        var r = Place(current.Chain with { Ops = [.. current.Chain.Ops.Select(o => o.Id == changed.Id ? changed : o)] }, early);
        foreach (var o in r.Ops.Where(o => !o.Fixed)) Reserve(o.CenterId, o.Days, -1);
        foreach (var o in current.Ops.Where(o => !o.Fixed)) Reserve(o.CenterId, o.Days);
        return r;
    }

    private FiniteResult Place(FiniteChain c, bool early)
    {
        var placed = new List<FinitePlaced>();
        var overlap = false;
        var lower = c.OrderDate.Date > _today ? c.OrderDate.Date : _today;
        for (var i = 0; i < c.Ops.Count;)
        {
            if (c.Ops[i].Fixed)
            {
                var f = c.Ops[i++];
                placed.Add(new(f.Id, f.CenterId, f.Start!.Value.Date, f.End!.Value.Date, f.Days ?? new Dictionary<DateTime, decimal>(), 0, true));
                continue;
            }
            var j = i;
            while (j < c.Ops.Count && !c.Ops[j].Fixed) j++;
            var segment = c.Ops.Skip(i).Take(j - i).ToList();
            var before = i > 0 ? c.Ops[i - 1] : null;
            var after = j < c.Ops.Count ? c.Ops[j] : null;
            var limit = after?.Start!.Value.Date ?? c.Due?.Date;
            var r = !early && limit is DateTime d && d >= lower ? Backward(segment, d, after, before, lower) : null;
            r ??= Forward(segment, lower, before);
            if (r is null)
            {
                foreach (var o in placed.Where(o => !o.Fixed)) Reserve(o.CenterId, o.Days, -1);
                return new(c, [], 0, false);
            }
            if (after is not null && r[^1].End > after.Start!.Value.Date) overlap = true;
            placed.AddRange(r);
            i = j;
        }
        var end = placed.Count == 0 ? (DateTime?)null : placed.Max(o => o.End);
        return new(c, placed, c.Due is DateTime due && end > due.Date ? (end.Value - due.Date).Days : 0, overlap);
    }

    private DateTime Step(WorkCalendar cal, int machines, DateTime d, int dir)
    {
        for (var n = 0; n < MaxDays; n++)
            if (cal.Rate(d = d.AddDays(dir), machines) > 0) return d;
        return d;
    }

    private bool Far(DateTime d) => d > _today.AddDays(MaxDays) || d < _today.AddDays(-MaxDays);

    /// <summary>Phần ngày công đoạn giữ nguyên đã dùng ở ngày d.</summary>
    private decimal Part(FiniteOp op, DateTime d)
    {
        var rate = calendars[op.CenterId].Rate(d, op.Machines);
        return rate <= 0 ? 1 : Math.Min(1, (op.Days?.GetValueOrDefault(d) ?? 0) / rate);
    }

    /// <summary>Ngày sớm nhất (và phần ngày đã dùng) công đoạn op được bắt đầu sau công đoạn prev xong ngày d.</summary>
    private (DateTime Day, decimal Used) After(FiniteOp prev, DateTime d, decimal used, FiniteOp op)
    {
        var (pc, cal) = (calendars[prev.CenterId], calendars[op.CenterId]);
        if (cal.Spec.QueueDays + prev.MoveDays == 0) return (d, used);
        for (var n = 0; n < prev.MoveDays; n++) d = Step(pc, prev.Machines, d, 1);
        for (var n = 0; n <= cal.Spec.QueueDays; n++) d = Step(cal, op.Machines, d, 1);
        return (d, 0);
    }

    private (DateTime Day, decimal Used) Earliest(FiniteOp first, DateTime lower, FiniteOp? before)
    {
        if (before is not null)
        {
            var end = before.End!.Value.Date;
            var (d, u) = After(before, end, Part(before, end), first);
            return d < lower ? (lower, 0) : (d, u);
        }
        var cal = calendars[first.CenterId];
        if (cal.Spec.QueueDays == 0) return (lower, 0);
        var s = cal.Rate(lower, first.Machines) > 0 ? lower : Step(cal, first.Machines, lower, 1);
        for (var n = 0; n < cal.Spec.QueueDays; n++) s = Step(cal, first.Machines, s, 1);
        return (s, 0);
    }

    private List<FinitePlaced>? Forward(List<FiniteOp> ops, DateTime lower, FiniteOp? before)
    {
        var r = new List<FinitePlaced>();
        var (d, used) = Earliest(ops[0], lower, before);
        for (var k = 0; k < ops.Count; k++)
        {
            if (k > 0) (d, used) = After(ops[k - 1], d, used, ops[k]);
            if (Fill(ops[k], ref d, ref used, 1) is { } p) r.Add(p);
            else { Undo(r); return null; }
        }
        return r;
    }

    private List<FinitePlaced>? Backward(List<FiniteOp> ops, DateTime limit, FiniteOp? after, FiniteOp? before, DateTime lower)
    {
        var r = new List<FinitePlaced>();
        var d = limit;
        var used = after is null ? 0 : Part(after, limit);
        for (var k = ops.Count - 1; k >= 0; k--)
        {
            var next = k < ops.Count - 1 ? ops[k + 1] : after;
            if (next is not null && calendars[next.CenterId].Spec.QueueDays + ops[k].MoveDays > 0)
            {
                for (var n = 0; n < calendars[next.CenterId].Spec.QueueDays; n++) d = Step(calendars[next.CenterId], next.Machines, d, -1);
                for (var n = 0; n <= ops[k].MoveDays; n++) d = Step(calendars[ops[k].CenterId], ops[k].Machines, d, -1);
                used = 0;
            }
            if (d >= lower && Fill(ops[k], ref d, ref used, -1, lower) is { } p) r.Insert(0, p);
            else { Undo(r); return null; }
        }
        var (min, taken) = Earliest(ops[0], lower, before);
        if (d > min || d == min && used + taken <= 1 + Tiny) return r;
        Undo(r);
        return null;
    }

    private void Undo(List<FinitePlaced> r)
    {
        foreach (var p in r) Reserve(p.CenterId, p.Days, -1);
    }

    /// <summary>Đặt giờ của một công đoạn vào các ngày còn trống từ ngày d theo hướng dir; giữ chỗ luôn. Trả null khi ra ngoài khoảng cho phép (không giữ chỗ).</summary>
    private FinitePlaced? Fill(FiniteOp op, ref DateTime d, ref decimal used, int dir, DateTime? lower = null)
    {
        var cal = calendars[op.CenterId];
        var days = new Dictionary<DateTime, decimal>();
        DateTime? first = null;
        var left = op.Load;
        var wait = 0;
        while (true)
        {
            if (Far(d) || d < lower) return null;
            var rate = cal.Rate(d, op.Machines);
            if (rate > 0)
            {
                if (left <= 0) { first ??= d; break; }
                var want = Math.Min(left, rate * Math.Max(0, 1 - used));
                var take = Math.Min(want, Free(op.CenterId, d));
                if (take < want - Tiny) wait++;
                take = take >= left ? left : decimal.Round(take, 3, MidpointRounding.ToZero);
                if (take > 0)
                {
                    first ??= d;
                    days[d] = take;
                    left -= take;
                    used += take / rate;
                    if (left <= 0) break;
                }
            }
            d = d.AddDays(dir);
            used = 0;
        }
        Reserve(op.CenterId, days);
        return dir > 0 ? new(op.Id, op.CenterId, first!.Value, d, days, wait, false) : new(op.Id, op.CenterId, d, first!.Value, days, wait, false);
    }
}
