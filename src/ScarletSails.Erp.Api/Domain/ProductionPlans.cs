using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Một kỳ của kế hoạch sản xuất (tuần từ thứ Hai hoặc tháng; kỳ đầu, kỳ cuối cắt theo khoảng ngày của kế hoạch).</summary>
public sealed record PlanPeriod(DateTime Start, DateTime End);

/// <summary>Số của một mặt hàng trong một kỳ. Planned = phần kế hoạch chưa ra lệnh (phần đã ra lệnh nằm trong Supply và tồn kho).</summary>
public sealed record PlanBalance(decimal Opening, decimal Demand, decimal Supply, decimal Planned, decimal Ending);

/// <summary>Giờ của một công đoạn cho một sản phẩm ở một trung tâm.</summary>
public sealed record PlanStep(int WorkCenterId, decimal SetupHours, decimal RunHours);

/// <summary>Kế hoạch sản xuất tổng thể (267): chia kỳ, gom diễn biến tồn theo kỳ, giờ cần từng trung tâm.</summary>
public static class ProductionPlans
{
    public const int MaxPeriods = 60;

    public static List<PlanPeriod> Periods(DateTime from, DateTime to, string bucket)
    {
        from = from.Date;
        to = to.Date;
        if (bucket is not ("week" or "month")) throw new ErpException("Kế hoạch chia theo tuần hoặc tháng.");
        if (to < from) throw new ErpException("Đến ngày không được trước từ ngày.");
        var r = new List<PlanPeriod>();
        for (var s = from; s <= to;)
        {
            var e = bucket == "week" ? s.AddDays(6 - ((int)s.DayOfWeek + 6) % 7) : new DateTime(s.Year, s.Month, 1).AddMonths(1).AddDays(-1);
            if (e > to) e = to;
            r.Add(new PlanPeriod(s, e));
            if (r.Count > MaxPeriods) throw new ErpException($"Kế hoạch tối đa {MaxPeriods} kỳ.");
            s = e.AddDays(1);
        }
        return r;
    }

    /// <summary>Gộp ngày vào kỳ kế hoạch: trước kế hoạch = ngày tính; trong kỳ = ngày đầu kỳ (không trước ngày tính); sau kế hoạch giữ nguyên ngày.</summary>
    public static Func<DateTime, DateTime> BucketOf(IReadOnlyList<PlanPeriod> periods, DateTime today)
    {
        today = today.Date;
        return d =>
        {
            d = d.Date < today ? today : d.Date;
            if (periods.Count == 0 || d < periods[0].Start) return today;
            var p = periods.FirstOrDefault(x => x.Start <= d && x.End >= d);
            return p is null ? d : p.Start < today ? today : p.Start;
        };
    }

    /// <summary>Gom diễn biến tồn của một mặt hàng theo kỳ; kỳ đã qua trả null. Diễn biến phải tính bằng <see cref="BucketOf"/> của cùng ngày tính.</summary>
    public static List<PlanBalance?> Balances(IReadOnlyList<PlanPeriod> periods, DateTime today, decimal onHand, IReadOnlyCollection<MrpLine> lines)
    {
        var r = new List<PlanBalance?>();
        decimal opening = onHand;
        var first = periods.FirstOrDefault(p => p.End >= today.Date);
        if (first is not null) opening += lines.Where(l => l.Date < first.Start).Sum(l => l.Supply - l.Demand);
        foreach (var p in periods)
        {
            if (p.End < today.Date) { r.Add(null); continue; }
            var mine = lines.Where(l => l.Kind != "OH" && l.Date >= p.Start && l.Date <= p.End).ToList();
            var demand = mine.Sum(l => l.Demand);
            var planned = mine.Where(l => l.Kind is "PLAN" or "MPS").Sum(l => l.Supply);
            var supply = mine.Sum(l => l.Supply) - planned;
            var ending = opening + supply + planned - demand;
            r.Add(new PlanBalance(opening, demand, supply, planned, ending));
            opening = ending;
        }
        return r;
    }

    /// <summary>Giờ cần của một số lượng sản xuất theo trung tâm: giờ chuẩn bị một lần + giờ máy × số lượng.</summary>
    public static Dictionary<int, decimal> Hours(IEnumerable<PlanStep> steps, decimal quantity)
    {
        var r = new Dictionary<int, decimal>();
        if (quantity <= 0) return r;
        foreach (var s in steps) r[s.WorkCenterId] = r.GetValueOrDefault(s.WorkCenterId) + Routing.Load(s.SetupHours, s.RunHours, quantity);
        return r;
    }

    /// <summary>Phần còn được ra lệnh của một ô.</summary>
    public static decimal ToOrder(decimal planned, decimal ordered) => Math.Max(0, planned - ordered);
}
