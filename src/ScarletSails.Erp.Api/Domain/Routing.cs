using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Thông số trung tâm công việc dùng cho lịch năng lực.</summary>
/// <param name="WorkDays">7 ký tự 0/1 từ thứ 2 đến chủ nhật.</param>
/// <param name="Efficiency">Hiệu suất % (100 = đúng giờ danh định).</param>
public sealed record WorkCenterSpec(int Id, string Code, int Units, decimal HoursPerShift, int Shifts, decimal Efficiency, string WorkDays, int QueueDays);

/// <summary>Một khoảng dừng máy (lệnh bảo trì) của một TSCĐ gắn trung tâm.</summary>
public sealed record Downtime(DateTime Start, DateTime End);

/// <summary>
/// Lịch năng lực của một trung tâm công việc: giờ năng lực từng ngày = số máy × giờ ca × số ca × hiệu suất (ngày làm việc trong tuần, không phải ngày lễ);
/// ngày ngoại lệ thay hẳn giờ năng lực (đã gồm hiệu suất, 0 = nghỉ); giờ dừng máy bảo trì của TSCĐ gắn trung tâm trừ vào (theo hiệu suất).
/// Làm thêm giờ ngoài ca (292): giờ làm thêm của ngày (đã trừ nghỉ) × số máy làm thêm (298; mặc định mọi máy) × hiệu suất cộng thêm vào năng lực, cả ngày nghỉ.
/// </summary>
public sealed class WorkCalendar
{
    private readonly HashSet<DateTime> _holidays;
    private readonly IReadOnlyDictionary<DateTime, decimal> _exceptions;
    private readonly Dictionary<DateTime, decimal> _downtime;
    private readonly IReadOnlyDictionary<DateTime, decimal> _overtime;
    private readonly IReadOnlyDictionary<DateTime, IReadOnlyList<(decimal Hours, int Units)>>? _overtimeUnits;

    public WorkCenterSpec Spec { get; }

    public WorkCalendar(WorkCenterSpec spec, IEnumerable<DateTime> holidays, IReadOnlyDictionary<DateTime, decimal>? exceptions = null,
        IEnumerable<Downtime>? downtimes = null, IReadOnlyDictionary<DateTime, decimal>? overtime = null, IReadOnlyDictionary<DateTime, IReadOnlyList<(decimal Hours, int Units)>>? overtimeUnits = null)
    {
        _overtime = overtime ?? new Dictionary<DateTime, decimal>();
        _overtimeUnits = overtimeUnits;
        Spec = spec;
        _holidays = holidays.Select(d => d.Date).ToHashSet();
        _exceptions = exceptions ?? new Dictionary<DateTime, decimal>();
        _downtime = Routing.DowntimeByDay(downtimes ?? [], UnitDailyHours);
    }

    /// <summary>Giờ danh định một máy / người một ngày làm việc (chưa nhân hiệu suất).</summary>
    public decimal UnitDailyHours => Spec.HoursPerShift * Spec.Shifts;

    /// <summary>Năng lực một ngày làm việc bình thường của cả trung tâm (đã nhân hiệu suất).</summary>
    public decimal NormalDaily => Spec.Units * UnitDailyHours * Spec.Efficiency / 100m;

    public bool IsWorkDay(DateTime d) => Spec.WorkDays[((int)d.DayOfWeek + 6) % 7] == '1' && !_holidays.Contains(d.Date);

    /// <summary>Giờ năng lực của trung tâm ngày <paramref name="d"/>: giờ trong ca (<see cref="NormalCapacity"/>) cộng giờ làm thêm.</summary>
    public decimal Capacity(DateTime d) => NormalCapacity(d) + OvertimeCapacity(d);

    /// <summary>Giờ làm thêm ngoài ca của ngày (một máy, đã trừ nghỉ, chưa nhân hiệu suất).</summary>
    public decimal OvertimeHours(DateTime d) => _overtime.GetValueOrDefault(d.Date);

    /// <summary>Năng lực làm thêm của cả trung tâm trong ngày: giờ máy làm thêm (số máy của từng lần làm thêm; không khai thì mọi máy) × hiệu suất.</summary>
    public decimal OvertimeCapacity(DateTime d) => OvertimeCapacity(d, Spec.Units);

    /// <summary>Năng lực làm thêm của <paramref name="machines"/> máy trong ngày: mỗi lần làm thêm giờ × min(số máy dùng, số máy làm thêm) × hiệu suất (298).</summary>
    private decimal OvertimeCapacity(DateTime d, int machines)
        => (_overtimeUnits is { } u && u.TryGetValue(d.Date, out var rows) ? rows.Sum(x => x.Hours * Math.Min(machines, x.Units)) : OvertimeHours(d) * machines) * Spec.Efficiency / 100m;

    /// <summary>Giờ năng lực trong ca của ngày (không gồm làm thêm): ngoại lệ, ngày làm việc, trừ dừng máy.</summary>
    public decimal NormalCapacity(DateTime d)
    {
        d = d.Date;
        if (_exceptions.TryGetValue(d, out var h)) return h;
        if (!IsWorkDay(d)) return 0;
        var down = _downtime.GetValueOrDefault(d) * Spec.Efficiency / 100m;
        return Math.Max(0, NormalDaily - down);
    }

    /// <summary>Giờ năng lực theo kế hoạch của ngày (ngoại lệ, ngày làm việc), không trừ dừng máy, không gồm làm thêm giờ — gợi ý công suất bình thường (286).</summary>
    public decimal PlannedCapacity(DateTime d)
    {
        d = d.Date;
        if (_exceptions.TryGetValue(d, out var h)) return h;
        return IsWorkDay(d) ? NormalDaily : 0;
    }

    /// <summary>Giờ máy một công đoạn dùng <paramref name="machines"/> máy làm được trong ngày: giờ trong ca theo tỷ lệ số máy, cộng giờ làm thêm của chừng đó máy
    /// (làm thêm chỉ một số máy thì một công đoạn 1 máy vẫn dùng trọn khung làm thêm).</summary>
    public decimal Rate(DateTime d, int machines)
    {
        var m = Math.Min(Math.Max(1, machines), Spec.Units);
        return NormalCapacity(d) * m / Spec.Units + OvertimeCapacity(d, m);
    }

    public decimal DowntimeHours(DateTime d) => _downtime.GetValueOrDefault(d.Date);
}

/// <summary>Công đoạn đưa vào lập lịch: giờ máy cần (chuẩn bị + giờ máy × SL), số máy dùng đồng thời, ngày chuyển sau công đoạn.</summary>
public sealed record ScheduleOp(int Seq, WorkCalendar Calendar, decimal Load, int Machines, int MoveDays);

public sealed record ScheduledOp(int Seq, DateTime Start, DateTime End);

public sealed record ScheduleResult(List<ScheduledOp> Ops, bool Late);

/// <summary>Công đoạn đã lập lịch cần phân bổ tải: giờ còn phải làm rải trên các ngày làm việc từ ngày bắt đầu đến ngày kết thúc.</summary>
public sealed record LoadOp(int Key, WorkCalendar Calendar, int Machines, DateTime Start, DateTime End, decimal Remaining);

public sealed record RoutingStep(decimal SetupHours, decimal RunHours, decimal Crew, decimal LaborRate, decimal MachineRate, decimal OverheadRate);

public sealed record RoutingCost(decimal Labor, decimal Machine, decimal Overhead, decimal LaborHours, decimal MachineHours);

/// <summary>
/// Công đoạn sản xuất (162): lập lịch lùi từ ngày phải xong theo lịch năng lực từng trung tâm (năng lực vô hạn — không xét tải của lệnh khác); lùi không kịp
/// (bắt đầu trước ngày sớm nhất) thì lập tiến từ ngày sớm nhất và đánh dấu trễ. Mỗi ngày chia theo phần ngày đã dùng nên nhiều công đoạn ngắn có thể cùng một
/// ngày. Ngày chờ của trung tâm (trước công đoạn) và ngày chuyển (sau công đoạn) tính bằng ngày làm việc của trung tâm, bắt đầu lại từ đầu ngày.
/// </summary>
public static class Routing
{
    private const int MaxDays = 3660;

    public static decimal Load(decimal setupHours, decimal runHours, decimal quantity) => decimal.Round(setupHours + runHours * quantity, 3, MidpointRounding.AwayFromZero);

    /// <summary>Giờ dừng máy theo ngày: mỗi TSCĐ mỗi ngày tối đa giờ danh định một máy (<paramref name="unitDaily"/>).</summary>
    public static Dictionary<DateTime, decimal> DowntimeByDay(IEnumerable<Downtime> downtimes, decimal unitDaily)
    {
        var r = new Dictionary<DateTime, decimal>();
        foreach (var x in downtimes)
        {
            if (x.End <= x.Start) continue;
            for (var d = x.Start.Date; d < x.End; d = d.AddDays(1))
            {
                var from = x.Start > d ? x.Start : d;
                var to = x.End < d.AddDays(1) ? x.End : d.AddDays(1);
                var h = Math.Min(unitDaily, (decimal)(to - from).TotalHours);
                if (h > 0) r[d] = r.GetValueOrDefault(d) + decimal.Round(h, 2, MidpointRounding.AwayFromZero);
            }
        }
        return r;
    }

    private static DateTime Step(WorkCalendar cal, int machines, DateTime d, int dir)
    {
        for (var i = 0; i < MaxDays; i++)
        {
            d = d.AddDays(dir);
            if (cal.Rate(d, machines) > 0) return d;
        }
        throw new ErpException($"Trung tâm {cal.Spec.Code} không có ngày làm việc nào trong {MaxDays / 366} năm — kiểm ngày làm việc / ngày ngoại lệ.");
    }

    private static DateTime Working(WorkCalendar cal, int machines, DateTime d, int dir) => cal.Rate(d, machines) > 0 ? d : Step(cal, machines, d, dir);

    /// <summary>Lập lịch các công đoạn (theo thứ tự) để xong trước hết ngày <paramref name="due"/>; không kịp thì lập tiến từ <paramref name="earliest"/>.</summary>
    public static ScheduleResult Schedule(IReadOnlyList<ScheduleOp> ops, DateTime earliest, DateTime? due)
    {
        if (ops.Count == 0) return new([], false);
        earliest = earliest.Date;
        if (due is null) return new(Forward(ops, earliest), false);
        var back = Backward(ops, due.Value.Date, out var first);
        return first >= earliest ? new(back, false) : new(Forward(ops, earliest), true);
    }

    /// <summary>
    /// Lùi: công đoạn cuối kết thúc ngày <paramref name="due"/>. Giữa hai công đoạn có (ngày chờ của trung tâm công đoạn sau + ngày chuyển của công đoạn
    /// trước) ngày làm việc trọn vẹn; không có thì công đoạn trước có thể xong cùng ngày công đoạn sau bắt đầu (chia phần ngày).
    /// <paramref name="first"/> = ngày đầu tiên của chuỗi (gồm ngày chờ trước công đoạn đầu).
    /// </summary>
    public static List<ScheduledOp> Backward(IReadOnlyList<ScheduleOp> ops, DateTime due, out DateTime first)
    {
        var res = new ScheduledOp[ops.Count];
        var d = due.Date;
        decimal used = 0;   // phần ngày d đã dùng (tính từ cuối ngày) bởi công đoạn sau
        for (var k = ops.Count - 1; k >= 0; k--)
        {
            var op = ops[k];
            var cal = op.Calendar;
            if (k < ops.Count - 1)
            {
                var next = ops[k + 1];
                var gap = next.Calendar.Spec.QueueDays + op.MoveDays;
                if (gap > 0)
                {
                    // d đang là ngày bắt đầu công đoạn sau: lùi qua các ngày chờ (lịch công đoạn sau) và ngày chuyển (lịch công đoạn này), rồi thêm một ngày.
                    for (var i = 0; i < next.Calendar.Spec.QueueDays; i++) d = Step(next.Calendar, next.Machines, d, -1);
                    for (var i = 0; i < op.MoveDays; i++) d = Step(cal, op.Machines, d, -1);
                    d = Step(cal, op.Machines, d, -1);
                    used = 0;
                }
            }
            if (cal.Rate(d, op.Machines) <= 0) { d = Step(cal, op.Machines, d, -1); used = 0; }
            if (used >= 1 && op.Load > 0) { d = Step(cal, op.Machines, d, -1); used = 0; }
            var end = d;
            var left = op.Load;
            while (left > 0)
            {
                var rate = cal.Rate(d, op.Machines);
                var avail = rate * (1 - used);
                if (left <= avail) { used += left / rate; break; }
                left -= avail;
                d = Step(cal, op.Machines, d, -1);
                used = 0;
            }
            res[k] = new ScheduledOp(op.Seq, d, end);
        }
        first = d;
        var q0 = ops[0];
        for (var i = 0; i < q0.Calendar.Spec.QueueDays; i++) first = Step(q0.Calendar, q0.Machines, first, -1);
        return res.ToList();
    }

    /// <summary>Tiến: chuỗi bắt đầu từ ngày <paramref name="start"/> (các ngày chờ trước công đoạn đầu tính từ ngày này); khoảng cách như <see cref="Backward"/>.</summary>
    public static List<ScheduledOp> Forward(IReadOnlyList<ScheduleOp> ops, DateTime start)
    {
        var res = new List<ScheduledOp>();
        var d = start.Date;
        decimal used = 0;   // phần ngày d đã dùng (tính từ đầu ngày)
        for (var k = 0; k < ops.Count; k++)
        {
            var op = ops[k];
            var cal = op.Calendar;
            if (k == 0)
            {
                if (cal.Spec.QueueDays > 0)
                {
                    d = Working(cal, op.Machines, d, 1);
                    for (var i = 0; i < cal.Spec.QueueDays; i++) d = Step(cal, op.Machines, d, 1);
                }
            }
            else
            {
                var prev = ops[k - 1];
                var gap = cal.Spec.QueueDays + prev.MoveDays;
                if (gap > 0)
                {
                    for (var i = 0; i < prev.MoveDays; i++) d = Step(prev.Calendar, prev.Machines, d, 1);
                    for (var i = 0; i < cal.Spec.QueueDays; i++) d = Step(cal, op.Machines, d, 1);
                    d = Step(cal, op.Machines, d, 1);
                    used = 0;
                }
            }
            if (cal.Rate(d, op.Machines) <= 0) { d = Step(cal, op.Machines, d, 1); used = 0; }
            if (used >= 1 && op.Load > 0) { d = Step(cal, op.Machines, d, 1); used = 0; }
            var begin = d;
            var left = op.Load;
            while (left > 0)
            {
                var rate = cal.Rate(d, op.Machines);
                var avail = rate * (1 - used);
                if (left <= avail) { used += left / rate; break; }
                left -= avail;
                d = Step(cal, op.Machines, d, 1);
                used = 0;
            }
            res.Add(new ScheduledOp(op.Seq, begin, d));
        }
        return res;
    }

    /// <summary>
    /// Rải giờ còn phải làm của công đoạn lên các ngày từ <paramref name="from"/> đến <paramref name="to"/> theo tỷ lệ năng lực ngày trong khoảng lịch của công
    /// đoạn. Công đoạn đã hết hạn (kết thúc trước <paramref name="from"/>) dồn hết vào ngày <paramref name="from"/> (quá hạn). Khoảng lịch không có ngày
    /// làm việc nào → dồn vào ngày bắt đầu.
    /// </summary>
    public static Dictionary<DateTime, decimal> Spread(LoadOp op, DateTime from, DateTime to, out bool overdue)
    {
        var r = new Dictionary<DateTime, decimal>();
        overdue = op.End.Date < from.Date;
        if (op.Remaining <= 0) return r;
        if (overdue) { r[from.Date] = op.Remaining; return r; }
        var s = op.Start.Date < from.Date ? from.Date : op.Start.Date;
        var days = new List<(DateTime D, decimal Rate)>();
        for (var d = s; d <= op.End.Date; d = d.AddDays(1))
        {
            var rate = op.Calendar.Rate(d, op.Machines);
            if (rate > 0) days.Add((d, rate));
        }
        if (days.Count == 0) days.Add((s, 1));
        var total = days.Sum(x => x.Rate);
        decimal given = 0;
        for (var i = 0; i < days.Count; i++)
        {
            var part = i == days.Count - 1 ? op.Remaining - given : decimal.Round(op.Remaining * days[i].Rate / total, 3, MidpointRounding.AwayFromZero);
            given += part;
            if (days[i].D <= to.Date && part != 0) r[days[i].D] = r.GetValueOrDefault(days[i].D) + part;
        }
        return r;
    }

    /// <summary>
    /// Giờ từng ngày của công đoạn: đã xếp vào giờ trống (269) thì theo giờ đã xếp tính từ <paramref name="from"/>, làm chậm hơn lịch thì phần còn thiếu dồn vào ngày cuối;
    /// chưa xếp hoặc quá hạn thì như <see cref="Spread"/>.
    /// </summary>
    public static Dictionary<DateTime, decimal> Allocate(LoadOp op, IEnumerable<KeyValuePair<DateTime, decimal>>? plan, DateTime from, DateTime to, out bool overdue)
    {
        var days = plan?.Where(p => p.Key >= from.Date).OrderBy(p => p.Key).ToList();
        if (days is null || days.Count == 0 || op.End.Date < from.Date || op.Remaining <= 0) return Spread(op, from, to, out overdue);
        overdue = false;
        var r = new Dictionary<DateTime, decimal>();
        var left = op.Remaining;
        foreach (var (d, h) in days)
        {
            var take = d == days[^1].Key ? left : Math.Min(left, h);
            if (take <= 0) break;
            r[d] = take;
            left -= take;
        }
        return r.Where(x => x.Key <= to.Date).ToDictionary(x => x.Key, x => x.Value);
    }

    /// <summary>Giờ còn phải làm: chưa báo lần nào thì gồm giờ chuẩn bị; SL còn = kế hoạch − (đạt + hỏng) đã báo; công đoạn đã kết thúc = 0.</summary>
    public static decimal Remaining(decimal setupHours, decimal runHours, decimal planned, decimal good, decimal scrap, bool reported, bool closed)
    {
        if (closed) return 0;
        var qty = Math.Max(0, planned - good - scrap);
        if (qty == 0 && reported) return 0;
        return decimal.Round((reported ? 0 : setupHours) + runHours * qty, 3, MidpointRounding.AwayFromZero);
    }

    /// <summary>Giờ máy / giờ công gợi ý cho một lần báo: chuẩn bị (lần báo đầu) + giờ máy × (đạt + hỏng); giờ công = giờ máy × số người.</summary>
    public static (decimal Machine, decimal Labor) Suggest(decimal setupHours, decimal runHours, decimal crew, decimal good, decimal scrap, bool first)
    {
        var m = decimal.Round((first ? setupHours : 0) + runHours * (good + scrap), 3, MidpointRounding.AwayFromZero);
        return (m, decimal.Round(m * crew, 3, MidpointRounding.AwayFromZero));
    }

    /// <summary>Giá thành định mức một sản phẩm từ quy trình với cỡ lô <paramref name="lotSize"/> (giờ chuẩn bị chia đều cho lô).</summary>
    public static RoutingCost StandardCost(IEnumerable<RoutingStep> steps, decimal lotSize)
    {
        if (lotSize <= 0) throw new ErpException("Cỡ lô phải lớn hơn 0.");
        decimal labor = 0, machine = 0, overhead = 0, lh = 0, mh = 0;
        foreach (var s in steps)
        {
            var hours = (s.SetupHours + s.RunHours * lotSize) / lotSize;
            mh += hours;
            lh += hours * s.Crew;
            machine += hours * s.MachineRate;
            overhead += hours * s.OverheadRate;
            labor += hours * s.Crew * s.LaborRate;
        }
        decimal R(decimal v, int n = 2) => decimal.Round(v, n, MidpointRounding.AwayFromZero);
        return new RoutingCost(R(labor), R(machine), R(overhead), R(lh, 5), R(mh, 5));
    }
}
