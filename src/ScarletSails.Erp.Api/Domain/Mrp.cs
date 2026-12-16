using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Thông số hoạch định của mặt hàng: tồn tại ngày tính, tồn an toàn, thời gian mua / sản xuất, SL đặt tối thiểu, bội số đặt, sản xuất hay mua.</summary>
public sealed record MrpItem(int ItemId, string Code, decimal OnHand, decimal SafetyStock, int LeadTimeDays, decimal MinOrderQty, decimal OrderMultiple, bool Make);

/// <summary>Định mức: SL NVL cho 1 thành phẩm (đã gồm hao hụt) + hao cố định mỗi lệnh (265), hiệu lực From – To (null = không giới hạn, 263).</summary>
public sealed record MrpBom(int ProductId, int MaterialId, decimal PerUnit, DateTime? From = null, DateTime? To = null, decimal Fixed = 0);

/// <summary>
/// Một luồng hàng theo ngày: nhu cầu (cần xuất) hoặc nguồn đã có (sẽ nhập); Quantity luôn dương.
/// Kind — nhu cầu: SO đơn bán, FC dự báo / kế hoạch, MO NVL của lệnh sản xuất, OUT xuất kho ngày sau, DEP NVL cho lệnh sản xuất dự kiến;
/// nguồn: PO đơn mua, PR đề nghị mua, MO thành phẩm của lệnh sản xuất, WIP đã hoàn thành chưa nhập kho, IN nhập kho ngày sau.
/// </summary>
public sealed record MrpFlow(int ItemId, DateTime Date, decimal Quantity, string Kind, string Source)
{
    /// <summary>Kho của lệnh sản xuất / gia công (kho thành phẩm hoặc kho NVL); null = lệnh không ghi kho. Khả năng đáp ứng theo kho dùng.</summary>
    public int? Warehouse { get; init; }
}

/// <summary>Lệnh dự kiến: cần có hàng vào ngày NeedDate, phải đặt / bắt đầu sản xuất ngày ReleaseDate (= NeedDate − thời gian; trễ thì là ngày tính).</summary>
public sealed record MrpPlanned(int Seq, int ItemId, bool Make, decimal Quantity, DateTime ReleaseDate, DateTime NeedDate, bool Late);

/// <summary>Dòng diễn biến tồn dự kiến của mặt hàng.</summary>
public sealed record MrpLine(DateTime Date, string Kind, string Source, decimal Demand, decimal Supply, decimal Balance, int? PlannedSeq = null);

public sealed record MrpItemResult(int ItemId, int Level, decimal OnHand, decimal SafetyStock, decimal Demand, decimal Supply, decimal Planned,
    decimal Ending, int PlannedCount, List<MrpLine> Lines);

public sealed record MrpResult(List<MrpItemResult> Items, List<MrpPlanned> Orders);

/// <summary>
/// Hoạch định nhu cầu vật tư (147): xét mặt hàng theo cấp trong định mức (thành phẩm trước, NVL sau). Mỗi mặt hàng: tồn tại ngày tính, cộng nguồn đã có,
/// trừ nhu cầu theo ngày (nhu cầu trước ngày tính coi như cần ngay); tồn dự kiến xuống dưới tồn an toàn thì lập lệnh dự kiến đủ bù (theo SL đặt tối thiểu /
/// bội số). Lệnh sản xuất dự kiến sinh nhu cầu NVL (SL × định mức) vào ngày bắt đầu sản xuất. Gộp theo ngày / tuần (thứ Hai) / tháng (ngày 01):
/// nhu cầu và nguồn trong kỳ coi như vào ngày đầu kỳ.
/// </summary>
public static class Mrp
{
    public static readonly string[] Buckets = ["day", "week", "month"];

    private static decimal R3(decimal v) => decimal.Round(v, 3, MidpointRounding.AwayFromZero);

    /// <summary>Ngày đại diện của kỳ chứa ngày d (không trước ngày tính).</summary>
    public static DateTime Bucket(DateTime d, DateTime start, string bucket)
    {
        var x = d.Date < start.Date ? start.Date : d.Date;
        x = bucket switch
        {
            "week" => x.AddDays(-(((int)x.DayOfWeek + 6) % 7)),
            "month" => new DateTime(x.Year, x.Month, 1),
            _ => x,
        };
        return x < start.Date ? start.Date : x;
    }

    /// <summary>SL đặt: không dưới SL đặt tối thiểu, làm tròn lên theo bội số đặt.</summary>
    public static decimal LotSize(decimal net, decimal minOrderQty, decimal multiple)
    {
        var q = Math.Max(net, minOrderQty);
        if (multiple > 0) q = Math.Ceiling(q / multiple) * multiple;
        return Math.Ceiling(q * 1000) / 1000;
    }

    /// <summary>Cấp của mặt hàng trong định mức (cấp thấp nhất nó xuất hiện): không là NVL của gì = 0; NVL = cấp lớn nhất của thành phẩm dùng nó + 1.
    /// Định mức vòng lặp (A cần B, B cần A) → null kèm các mặt hàng trong vòng.</summary>
    public static (Dictionary<int, int>? Levels, List<int> Cycle) Levels(IEnumerable<int> items, IReadOnlyCollection<MrpBom> bom)
    {
        var nodes = items.Concat(bom.Select(b => b.ProductId)).Concat(bom.Select(b => b.MaterialId)).ToHashSet();
        var edges = bom.Where(b => b.ProductId != b.MaterialId).Select(b => (b.ProductId, b.MaterialId)).Distinct().ToList();
        var children = edges.ToLookup(e => e.ProductId, e => e.MaterialId);
        var indeg = nodes.ToDictionary(n => n, n => 0);
        foreach (var e in edges) indeg[e.MaterialId]++;
        var level = nodes.ToDictionary(n => n, _ => 0);
        var queue = new Queue<int>(nodes.Where(n => indeg[n] == 0));
        var seen = 0;
        while (queue.Count > 0)
        {
            var n = queue.Dequeue();
            seen++;
            foreach (var c in children[n])
            {
                level[c] = Math.Max(level[c], level[n] + 1);
                if (--indeg[c] == 0) queue.Enqueue(c);
            }
        }
        if (seen == nodes.Count) return (level, []);
        // Còn lại = trong vòng hoặc nằm dưới vòng; bỏ dần mặt hàng không còn NVL nào trong phần còn lại → chỉ giữ các mặt hàng thuộc vòng.
        var rest = indeg.Where(x => x.Value > 0).Select(x => x.Key).ToHashSet();
        while (rest.RemoveWhere(n => !children[n].Any(rest.Contains)) > 0) { }
        return (null, rest.OrderBy(x => x).ToList());
    }

    /// <summary>Dự báo được trừ bởi đơn bán cùng mặt hàng cùng tháng (đơn bán đã là một phần dự báo): bớt dần từ dòng dự báo sớm nhất của tháng.</summary>
    public static List<MrpFlow> ConsumeForecast(IEnumerable<MrpFlow> forecasts, IEnumerable<MrpFlow> sales)
    {
        var sold = sales.GroupBy(s => (s.ItemId, s.Date.Year, s.Date.Month)).ToDictionary(g => g.Key, g => g.Sum(s => s.Quantity));
        var result = new List<MrpFlow>();
        foreach (var f in forecasts.OrderBy(f => f.ItemId).ThenBy(f => f.Date))
        {
            var key = (f.ItemId, f.Date.Year, f.Date.Month);
            var left = sold.GetValueOrDefault(key);
            var take = Math.Min(left, f.Quantity);
            if (take > 0) sold[key] = left - take;
            if (f.Quantity - take > 0) result.Add(f with { Quantity = f.Quantity - take });
        }
        return result;
    }

    public static MrpResult Run(DateTime start, DateTime end, string bucket, IReadOnlyDictionary<int, MrpItem> items, IReadOnlyCollection<MrpBom> bom,
        IReadOnlyCollection<MrpFlow> demands, IReadOnlyCollection<MrpFlow> supplies, Func<int, decimal, DateTime, DateTime?>? makeRelease = null)
    {
        start = start.Date;
        end = end.Date;
        if (!Buckets.Contains(bucket)) throw new ErpException("Cách gộp kỳ phải là ngày, tuần hoặc tháng.");
        var usedBom = bom.Where(b => items.ContainsKey(b.ProductId) && items.ContainsKey(b.MaterialId)).ToList();
        var (levels, cycle) = Levels(items.Keys, usedBom);
        if (levels is null)
            throw new ErpException("Định mức NVL bị vòng lặp (thành phẩm là NVL của chính nó qua nhiều cấp): "
                + string.Join(", ", cycle.Select(c => items.TryGetValue(c, out var it) ? it.Code : c.ToString()).Order(StringComparer.Ordinal)) + ".");
        var materials = usedBom.ToLookup(b => b.ProductId);
        var demandBy = demands.Where(d => d.Quantity > 0 && d.Date.Date <= end).GroupBy(d => d.ItemId).ToDictionary(g => g.Key, g => g.ToList());
        var supplyBy = supplies.Where(s => s.Quantity > 0 && s.Date.Date <= end).ToLookup(s => s.ItemId);
        var orders = new List<MrpPlanned>();
        var results = new List<MrpItemResult>();

        foreach (var it in items.Values.OrderBy(i => levels[i.ItemId]).ThenBy(i => i.Code, StringComparer.Ordinal))
        {
            var ds = demandBy.GetValueOrDefault(it.ItemId) ?? [];
            var ss = supplyBy[it.ItemId].ToList();
            var safety = Math.Max(0, it.SafetyStock);
            if (ds.Count == 0 && ss.Count == 0 && it.OnHand >= safety) continue;

            var events = ss.Select(s => (Date: Bucket(s.Date, start, bucket), Supply: true, Flow: s))
                .Concat(ds.Select(d => (Date: Bucket(d.Date, start, bucket), Supply: false, Flow: d)))
                .OrderBy(e => e.Date).ThenBy(e => e.Supply ? 0 : 1).ThenBy(e => e.Flow.Date).ToList();
            var balance = it.OnHand;
            var lines = new List<MrpLine> { new(start, "OH", "Tồn kho tại ngày tính", 0, 0, balance) };
            decimal planned = 0;
            var count = 0;

            void Plan(DateTime need)
            {
                var qty = LotSize(safety - balance, it.MinOrderQty, it.OrderMultiple);
                if (qty <= 0) return;
                // Sản xuất có quy trình công nghệ (162): ngày bắt đầu lập lịch lùi theo công đoạn / năng lực từ ngày cần; không có thì theo số ngày cố định.
                var release = (it.Make ? makeRelease?.Invoke(it.ItemId, qty, need) : null) ?? need.AddDays(-it.LeadTimeDays);
                var late = release < start;
                if (late) release = start;
                var seq = orders.Count + 1;
                orders.Add(new MrpPlanned(seq, it.ItemId, it.Make, qty, release, need, late));
                balance += qty;
                planned += qty;
                count++;
                lines.Add(new MrpLine(need, "PLAN", it.Make ? "Lệnh sản xuất dự kiến" : "Mua dự kiến", 0, qty, balance, seq));
                if (!it.Make) return;
                // Định mức có hiệu lực vào ngày bắt đầu sản xuất.
                foreach (var m in materials[it.ItemId].Where(m => (m.From is null || m.From <= release) && (m.To is null || m.To >= release)))
                {
                    var q = R3(qty * m.PerUnit + m.Fixed);
                    if (q <= 0) continue;
                    if (!demandBy.TryGetValue(m.MaterialId, out var list)) demandBy[m.MaterialId] = list = [];
                    list.Add(new MrpFlow(m.MaterialId, release, q, "DEP", $"NVL cho lệnh sản xuất dự kiến {it.Code} ({qty:0.###})"));
                }
            }

            // Ngày tính luôn được xét (thiếu tồn an toàn ngay cả khi không có nhu cầu), sau nhu cầu / nguồn cùng ngày.
            var days = events.GroupBy(e => e.Date).Select(g => (Date: g.Key, Events: g.ToList())).ToList();
            if (days.Count == 0 || days[0].Date > start) days.Insert(0, (start, []));
            foreach (var (date, dayEvents) in days)
            {
                foreach (var e in dayEvents)
                {
                    if (e.Supply) balance += e.Flow.Quantity;
                    else balance -= e.Flow.Quantity;
                    lines.Add(new MrpLine(date, e.Flow.Kind, e.Flow.Source, e.Supply ? 0 : e.Flow.Quantity, e.Supply ? e.Flow.Quantity : 0, balance));
                }
                if (balance < safety) Plan(date);
            }
            results.Add(new MrpItemResult(it.ItemId, levels[it.ItemId], it.OnHand, safety, ds.Sum(d => d.Quantity), ss.Sum(s => s.Quantity), planned,
                balance, count, lines));
        }
        return new MrpResult(results, orders);
    }
}
