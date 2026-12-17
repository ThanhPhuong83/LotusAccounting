using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Thông số hoạch định của mặt hàng: tồn tại ngày tính, tồn an toàn, thời gian mua / sản xuất, SL đặt tối thiểu, bội số đặt, sản xuất hay mua.</summary>
public sealed record MrpItem(int ItemId, string Code, decimal OnHand, decimal SafetyStock, int LeadTimeDays, decimal MinOrderQty, decimal OrderMultiple, bool Make)
{
    /// <summary>Nhà máy cấp hàng (270): lệnh dự kiến của mặt hàng ở nhà máy này là điều chuyển, không phải sản xuất hay mua. Null = tự sản xuất hoặc mua.</summary>
    public string? TransferFrom { get; init; }
}

/// <summary>Định mức: SL NVL cho 1 thành phẩm (đã gồm hao hụt) + hao cố định mỗi lệnh (265), hiệu lực From – To (null = không giới hạn, 263).</summary>
public sealed record MrpBom(int ProductId, int MaterialId, decimal PerUnit, DateTime? From = null, DateTime? To = null, decimal Fixed = 0);

/// <summary>
/// Một luồng hàng theo ngày: nhu cầu (cần xuất) hoặc nguồn đã có (sẽ nhập); Quantity luôn dương.
/// Kind — nhu cầu: SO đơn bán, FC dự báo / kế hoạch, MO NVL của lệnh sản xuất, OUT xuất kho ngày sau, DEP NVL cho lệnh sản xuất dự kiến;
/// nguồn: PO đơn mua, PR đề nghị mua, MO thành phẩm của lệnh sản xuất, WIP đã hoàn thành chưa nhập kho, IN nhập kho ngày sau,
/// BY phụ phẩm còn phải thu của lệnh sản xuất, BYP phụ phẩm của lệnh sản xuất dự kiến, TR lệnh điều chuyển giữa nhà máy (cả nhu cầu ở kho đi).
/// </summary>
public sealed record MrpFlow(int ItemId, DateTime Date, decimal Quantity, string Kind, string Source)
{
    /// <summary>Kho của lệnh sản xuất / gia công (kho thành phẩm hoặc kho NVL); null = lệnh không ghi kho. Khả năng đáp ứng theo kho dùng.</summary>
    public int? Warehouse { get; init; }
    /// <summary>Chứng từ và dòng chứng từ của luồng (268): đơn bán / đơn mua / đề nghị mua, lệnh sản xuất, lệnh gia công; DEP: số thứ tự lệnh dự kiến. Null = không gắn chứng từ.</summary>
    public int? Doc { get; init; }
    public int? Line { get; init; }
    /// <summary>SL cả dòng chứng từ (gồm phần đã nhận / đã làm); null = bằng Quantity.</summary>
    public decimal? Total { get; init; }
    /// <summary>Lệnh sản xuất đã xếp lịch theo giờ máy (269): ngày hoàn thành ghi trên lệnh, còn Date là ngày xong theo lịch. Null = chưa xếp.</summary>
    public DateTime? Due { get; init; }
}

/// <summary>Lệnh dự kiến: cần có hàng vào ngày NeedDate, phải đặt / bắt đầu sản xuất ngày ReleaseDate (= NeedDate − thời gian; trễ thì là ngày tính).</summary>
public sealed record MrpPlanned(int Seq, int ItemId, bool Make, decimal Quantity, DateTime ReleaseDate, DateTime NeedDate, bool Late)
{
    /// <summary>Nhà máy cần hàng, nhà máy cấp hàng (270); SourcePlantId khác null = điều chuyển.</summary>
    public int? PlantId { get; init; }
    public int? SourcePlantId { get; init; }
    /// <summary>Lấy từ ô kế hoạch sản xuất đã chốt (267); null = phần mềm tự đề xuất.</summary>
    public int? PlanId { get; init; }
    public DateTime? Period { get; init; }
}

/// <summary>Số còn phải ra lệnh của một ô kế hoạch sản xuất (267): kỳ bắt đầu ngày Period, hàng xong ngày Need (cuối kỳ).</summary>
public sealed record MrpPlanQty(int PlanId, int ItemId, DateTime Period, DateTime Need, decimal Quantity);

/// <summary>Phụ phẩm, phế liệu thu hồi được khi làm 1 thành phẩm (266), hiệu lực From – To như định mức.</summary>
public sealed record MrpByproduct(int ProductId, int ItemId, decimal PerUnit, DateTime? From = null, DateTime? To = null);

/// <summary>Lệnh sản xuất có lịch công đoạn xong muộn hơn ngày đang cần: vẫn dùng lệnh đó, không đề xuất làm thêm, nêu ra để xếp lại lịch hoặc dời ngày giao.</summary>
public sealed record MrpSlip(int ItemId, string Source, DateTime Need, DateTime Finish);

/// <summary>Tuỳ chọn khi hoạch định theo kế hoạch sản xuất (267).</summary>
public sealed class MrpOptions
{
    /// <summary>Phụ phẩm của lệnh sản xuất dự kiến, tính là nguồn vào ngày xong lệnh.</summary>
    public IReadOnlyCollection<MrpByproduct> Byproducts { get; init; } = [];
    /// <summary>Số sản xuất đã chốt: lấy đúng, không tính lại.</summary>
    public IReadOnlyCollection<MrpPlanQty> Plan { get; init; } = [];
    /// <summary>Khoảng ngày không tự đề xuất (mặt hàng → các khoảng): thiếu trong khoảng thì đề xuất vào ngày đầu tiên sau khoảng, đánh dấu trễ.</summary>
    public IReadOnlyDictionary<int, List<(DateTime From, DateTime To)>> Closed { get; init; } = new Dictionary<int, List<(DateTime, DateTime)>>();
    /// <summary>Gộp kỳ theo cách riêng (bảng kế hoạch); null = theo ngày / tuần / tháng.</summary>
    public Func<DateTime, DateTime>? BucketOf { get; init; }
    /// <summary>Nhắc điều chỉnh chứng từ đang có (268); null = không nhắc, thiếu là đề xuất thêm.</summary>
    public MrpAdviceRule? Advice { get; init; }
}

/// <param name="Tolerance">Lệch dưới số ngày này thì không nhắc.</param>
/// <param name="Horizon">Chứng từ ghi ngày muộn hơn ngày cần tối đa số ngày này thì nhắc kéo sớm thay cho đề xuất thêm; null = không giới hạn.</param>
public sealed record MrpAdviceRule(int Tolerance = 0, int? Horizon = null);

/// <summary>
/// Nhắc điều chỉnh một dòng đơn mua / đề nghị mua / lệnh sản xuất / lệnh gia công đang có. Action: in kéo sớm, out dời muộn, overdue đã quá ngày mà đang cần ngay,
/// reduce giảm số lượng, cancel không còn cần. Quantity = SL còn phải nhận / làm, NewQuantity = SL còn lại nên giữ.
/// </summary>
public sealed record MrpAdvice(int ItemId, string Action, string Kind, int Doc, int Line, decimal Quantity, decimal NewQuantity, DateTime OldDate, DateTime? NewDate, string Reason)
{
    public int? PlantId { get; init; }
}

/// <summary>Thiếu trong khoảng không tự đề xuất: ngày cần, số thiếu, ngày đề xuất được dời đến (null = khoảng dài hết kỳ hoạch định).</summary>
public sealed record MrpHeld(int ItemId, DateTime Need, decimal Short, DateTime? To);

/// <summary>
/// Một phần nguồn phục vụ một nhu cầu. FromKind như loại nguồn của <see cref="MrpFlow"/> thêm OH tồn kho, PLAN / MPS lệnh dự kiến (FromDoc = số thứ tự), NONE chưa có nguồn;
/// ToKind như loại nhu cầu, thêm FREE phần nguồn chưa gắn nhu cầu nào.
/// </summary>
public sealed record MrpPeg(int ItemId, decimal Quantity, string FromKind, int? FromDoc, string FromSource, DateTime FromDate, string ToKind, int? ToDoc, int? ToLine, string ToSource, DateTime ToDate);

/// <summary>Dòng diễn biến tồn dự kiến của mặt hàng.</summary>
public sealed record MrpLine(DateTime Date, string Kind, string Source, decimal Demand, decimal Supply, decimal Balance, int? PlannedSeq = null);

public sealed record MrpItemResult(int ItemId, int Level, decimal OnHand, decimal SafetyStock, decimal Demand, decimal Supply, decimal Planned,
    decimal Ending, int PlannedCount, List<MrpLine> Lines)
{
    /// <summary>Nhà máy (270) và nhà máy cấp hàng; null = không tính theo nhà máy / tự làm hoặc mua.</summary>
    public int? PlantId { get; init; }
    public int? SourcePlantId { get; init; }
    public bool Make { get; init; }
}

public sealed record MrpResult(List<MrpItemResult> Items, List<MrpPlanned> Orders)
{
    public List<MrpAdvice> Advices { get; init; } = [];
    public List<MrpHeld> Held { get; init; } = [];
    public List<MrpSlip> Slips { get; init; } = [];
    public List<MrpPeg> Pegs { get; init; } = [];
}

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
        IReadOnlyCollection<MrpFlow> demands, IReadOnlyCollection<MrpFlow> supplies, Func<int, decimal, DateTime, DateTime?>? makeRelease = null,
        MrpOptions? options = null)
    {
        options ??= new MrpOptions();
        start = start.Date;
        end = end.Date;
        if (!Buckets.Contains(bucket)) throw new ErpException("Cách gộp kỳ phải là ngày, tuần hoặc tháng.");
        var usedBom = bom.Where(b => items.ContainsKey(b.ProductId) && items.ContainsKey(b.MaterialId)).ToList();
        var (levels, cycle) = Levels(items.Keys, usedBom);
        if (levels is null)
            throw new ErpException("Định mức NVL bị vòng lặp (thành phẩm là NVL của chính nó qua nhiều cấp): "
                + string.Join(", ", cycle.Select(c => items.TryGetValue(c, out var it) ? it.Code : c.ToString()).Order(StringComparer.Ordinal)) + ".");
        // Phụ phẩm xét sau lệnh sinh ra nó. Phụ phẩm lại là nguyên liệu của chính chuỗi đó (tái sinh nhiều cấp) thì không xếp được thứ tự: bỏ khỏi nguồn dự kiến.
        var byproducts = options.Byproducts.Where(b => b.PerUnit > 0 && b.ProductId != b.ItemId && items.ContainsKey(b.ProductId) && items.ContainsKey(b.ItemId)).ToList();
        if (byproducts.Count > 0)
        {
            static MrpBom Edge(MrpByproduct b) => new(b.ProductId, b.ItemId, b.PerUnit);
            if (Levels(items.Keys, [.. usedBom, .. byproducts.Select(Edge)]).Levels is { } all) levels = all;
            else
            {
                var kept = new List<MrpByproduct>();
                foreach (var g in byproducts.GroupBy(b => (b.ProductId, b.ItemId)))
                    if (Levels(items.Keys, [.. usedBom, .. kept.Select(Edge), Edge(g.First())]).Levels is { } next) { kept.AddRange(g); levels = next; }
                byproducts = kept;
            }
        }
        var yields = byproducts.ToLookup(b => b.ProductId);
        var materials = usedBom.ToLookup(b => b.ProductId);
        var demandBy = demands.Where(d => d.Quantity > 0 && d.Date.Date <= end).GroupBy(d => d.ItemId).ToDictionary(g => g.Key, g => g.ToList());
        var supplyBy = supplies.Where(s => s.Quantity > 0 && (s.Date.Date <= end || s.Due?.Date <= end)).GroupBy(s => s.ItemId).ToDictionary(g => g.Key, g => g.ToList());
        var planBy = options.Plan.Where(c => c.Quantity > 0 && c.Need.Date <= end).ToLookup(c => c.ItemId);
        var bucketOf = options.BucketOf ?? (d => Bucket(d, start, bucket));
        var orders = new List<MrpPlanned>();
        var results = new List<MrpItemResult>();
        var advices = new List<MrpAdvice>();
        var held = new List<MrpHeld>();
        var slips = new List<MrpSlip>();
        var pegs = new List<MrpPeg>();
        // Nhu cầu sau kỳ hoạch định không lập lệnh, nhưng chứng từ đang có phục vụ nó thì không coi là thừa.
        var laterBy = options.Advice is null ? null : demands.Where(d => d.Quantity > 0 && d.Date.Date > end).ToLookup(d => d.ItemId);

        foreach (var it in items.Values.OrderBy(i => levels[i.ItemId]).ThenBy(i => i.Code, StringComparer.Ordinal))
        {
            var ds = demandBy.GetValueOrDefault(it.ItemId) ?? [];
            var ss = supplyBy.GetValueOrDefault(it.ItemId) ?? [];
            var safety = Math.Max(0, it.SafetyStock);
            var cells = planBy[it.ItemId].OrderBy(c => c.Need).ToList();
            if (ds.Count == 0 && ss.Count == 0 && cells.Count == 0 && it.OnHand >= safety) continue;

            var events = ss.Select(s => (Date: bucketOf(s.Date), Supply: true, Flow: s))
                .Concat(ds.Select(d => (Date: bucketOf(d.Date), Supply: false, Flow: d)))
                .OrderBy(e => e.Date).ThenBy(e => e.Supply ? 0 : 1).ThenBy(e => e.Flow.Date).ToList();
            var balance = it.OnHand;
            var lines = new List<MrpLine> { new(start, "OH", "Tồn kho tại ngày tính", 0, 0, balance) };
            decimal planned = 0;
            var count = 0;
            // Thứ tự nguồn vào, nhu cầu ra để truy nguồn nào phục vụ nhu cầu nào.
            var receipts = new List<MrpFlow>();
            var needs = new List<MrpFlow>();
            if (it.OnHand > 0) receipts.Add(new MrpFlow(it.ItemId, start, it.OnHand, "OH", "Tồn kho"));
            if (it.OnHand < 0) needs.Add(new MrpFlow(it.ItemId, start, -it.OnHand, "OH", "Tồn kho âm"));
            var proposed = new List<(DateTime Date, decimal Quantity, bool Cell)>();

            var proposal = it.TransferFrom is { } from ? $"Điều chuyển dự kiến từ {from}" : it.Make ? "Lệnh sản xuất dự kiến" : "Mua dự kiến";

            // Lập lệnh dự kiến, tính ngày bắt đầu và nhu cầu NVL. Số của kế hoạch chốt: NVL phải có từ đầu kỳ kế hoạch (hoặc sớm hơn nếu thời gian làm dài hơn kỳ).
            void Add(decimal qty, DateTime need, DateTime date, MrpPlanQty? cell, bool postponed)
            {
                // Sản xuất có quy trình công nghệ (162): ngày bắt đầu lập lịch lùi theo công đoạn / năng lực từ ngày cần; không có thì theo số ngày cố định.
                var release = (it.Make ? makeRelease?.Invoke(it.ItemId, qty, need) : null) ?? need.AddDays(-it.LeadTimeDays);
                var late = release < start || postponed;
                if (cell is not null && cell.Period < release) release = cell.Period;
                if (release < start) release = start;
                var seq = orders.Count + 1;
                orders.Add(new MrpPlanned(seq, it.ItemId, it.Make, qty, release, need, late) { PlanId = cell?.PlanId, Period = cell?.Period });
                balance += qty;
                planned += qty;
                count++;
                receipts.Add(new MrpFlow(it.ItemId, need, qty, cell is null ? "PLAN" : "MPS", proposal) { Doc = seq });
                proposed.Add((date, qty, cell is not null));
                lines.Add(cell is null ? new MrpLine(date, "PLAN", proposal, 0, qty, balance, seq)
                    : new MrpLine(date, "MPS", "Kế hoạch sản xuất đã chốt, chưa ra lệnh", 0, qty, balance, seq));
                if (!it.Make) return;
                // Định mức có hiệu lực vào ngày bắt đầu sản xuất.
                foreach (var m in materials[it.ItemId].Where(m => (m.From is null || m.From <= release) && (m.To is null || m.To >= release)))
                {
                    var q = R3(qty * m.PerUnit + m.Fixed);
                    if (q <= 0) continue;
                    if (!demandBy.TryGetValue(m.MaterialId, out var list)) demandBy[m.MaterialId] = list = [];
                    list.Add(new MrpFlow(m.MaterialId, release, q, "DEP", it.TransferFrom is null ? $"NVL cho lệnh sản xuất dự kiến {it.Code} ({qty:0.###})" : $"Điều chuyển dự kiến đi {it.Code} ({qty:0.###})") { Doc = seq });
                }
                foreach (var b in yields[it.ItemId].Where(b => need <= end && (b.From is null || b.From <= release) && (b.To is null || b.To >= release)))
                {
                    var q = R3(qty * b.PerUnit);
                    if (q <= 0) continue;
                    if (!supplyBy.TryGetValue(b.ItemId, out var list)) supplyBy[b.ItemId] = list = [];
                    list.Add(new MrpFlow(b.ItemId, need, q, "BYP", $"Phụ phẩm lệnh sản xuất dự kiến {it.Code} ({qty:0.###})") { Doc = seq });
                }
            }

            // Ngày đầu tiên từ ngày d được tự đề xuất.
            var closed = options.Closed.GetValueOrDefault(it.ItemId) ?? [];
            DateTime Open(DateTime d)
            {
                for (var moved = true; moved;)
                {
                    moved = false;
                    foreach (var (f, t) in closed)
                        if (d >= f && d <= t) { d = t.AddDays(1); moved = true; }
                }
                return d;
            }

            // Ngày tính luôn được xét (thiếu tồn an toàn ngay cả khi không có nhu cầu), sau nhu cầu / nguồn cùng ngày.
            var days = events.GroupBy(e => e.Date).ToDictionary(g => g.Key, g => g.ToList());
            var planDays = cells.ToLookup(c => bucketOf(c.Need));
            var queue = new SortedSet<DateTime>(days.Keys.Concat(planDays.Select(g => g.Key))) { start };
            var postponed = false;
            var pulled = new HashSet<MrpFlow>(ReferenceEqualityComparer.Instance);
            while (queue.Count > 0)
            {
                var date = queue.Min;
                queue.Remove(date);
                foreach (var c in planDays[date]) Add(c.Quantity, c.Need.Date, date, c, false);
                foreach (var e in days.GetValueOrDefault(date) ?? [])
                {
                    if (pulled.Contains(e.Flow)) continue;
                    (e.Supply ? receipts : needs).Add(e.Flow);
                    if (e.Supply) balance += e.Flow.Quantity;
                    else balance -= e.Flow.Quantity;
                    lines.Add(new MrpLine(date, e.Flow.Kind, e.Flow.Source, e.Supply ? 0 : e.Flow.Quantity, e.Supply ? e.Flow.Quantity : 0, balance));
                }
                // Lệnh đã hẹn xong không muộn hơn ngày này, chỉ lịch công đoạn xong muộn: vẫn là nguồn của nhu cầu, không đề xuất làm thêm.
                if (balance < safety)
                    foreach (var e in events.Where(e => e.Supply && e.Date > date && e.Flow.Due is DateTime due && bucketOf(due) <= date && !pulled.Contains(e.Flow)))
                    {
                        pulled.Add(e.Flow);
                        receipts.Add(e.Flow);
                        balance += e.Flow.Quantity;
                        lines.Add(new MrpLine(date, e.Flow.Kind, $"{e.Flow.Source}, cần từ ngày này", 0, e.Flow.Quantity, balance));
                        slips.Add(new MrpSlip(it.ItemId, e.Flow.Source, date, e.Flow.Date.Date));
                        if (balance >= safety) break;
                    }
                // Nhắc điều chỉnh: thiếu thì dùng chứng từ đang có ghi ngày muộn hơn trước, chưa đủ mới đề xuất thêm.
                if (balance < safety && options.Advice is { } rule)
                    foreach (var e in events.Where(e => e.Supply && e.Date > date && Mrp.CanAdjust(e.Flow) && !pulled.Contains(e.Flow)
                                 && (rule.Horizon is null || (e.Flow.Date.Date - date).Days <= rule.Horizon)))
                    {
                        pulled.Add(e.Flow);
                        receipts.Add(e.Flow);
                        balance += e.Flow.Quantity;
                        lines.Add(new MrpLine(date, e.Flow.Kind, $"{e.Flow.Source} (ghi ngày {e.Flow.Date:dd'/'MM'/'yyyy}, cần từ ngày này)", 0, e.Flow.Quantity, balance));
                        if (balance >= safety) break;
                    }
                if (balance >= safety || date > end) { postponed = false; continue; }
                var open = Open(date);
                if (open > date)
                {
                    if (!postponed) held.Add(new MrpHeld(it.ItemId, date, safety - balance, open <= end ? open : null));
                    postponed = true;
                    if (open <= end) queue.Add(open);
                    continue;
                }
                var qty = LotSize(safety - balance, it.MinOrderQty, it.OrderMultiple);
                if (qty > 0) Add(qty, date, date, null, postponed);
                postponed = false;
            }
            results.Add(new MrpItemResult(it.ItemId, levels[it.ItemId], it.OnHand, safety, ds.Sum(d => d.Quantity), ss.Sum(s => s.Quantity), planned,
                balance, count, lines) { Make = it.Make });
            Peg(pegs, it.ItemId, receipts, needs);
            if (options.Advice is { } r) Advise(advices, r, it, safety, start, end, bucketOf, ss, ds, laterBy![it.ItemId], proposed);
        }
        return new MrpResult(results, orders) { Advices = advices, Held = held, Pegs = pegs, Slips = slips };
    }

    /// <summary>Chứng từ đang có mà người dùng còn đổi được ngày, số lượng.</summary>
    private static bool CanAdjust(MrpFlow f) => f.Kind is "PO" or "PR" or "MO" or "SC" && f.Doc is not null && f.Line is not null;

    /// <summary>Gắn nguồn với nhu cầu theo thứ tự ngày: nguồn vào trước phục vụ nhu cầu đến trước.</summary>
    private static void Peg(List<MrpPeg> pegs, int itemId, List<MrpFlow> receipts, List<MrpFlow> needs)
    {
        var r = 0;
        var left = receipts.Count > 0 ? receipts[0].Quantity : 0;
        foreach (var n in needs)
        {
            var q = n.Quantity;
            while (q > 0 && r < receipts.Count)
            {
                var take = Math.Min(q, left);
                if (take > 0)
                {
                    var s = receipts[r];
                    pegs.Add(new MrpPeg(itemId, take, s.Kind, s.Doc, s.Source, s.Date.Date, n.Kind, n.Doc, n.Line, n.Source, n.Date.Date));
                    q -= take;
                    left -= take;
                }
                if (left <= 0 && ++r < receipts.Count) left = receipts[r].Quantity;
            }
            if (q > 0) pegs.Add(new MrpPeg(itemId, q, "NONE", null, "Chưa có nguồn", n.Date.Date, n.Kind, n.Doc, n.Line, n.Source, n.Date.Date));
        }
        for (; r < receipts.Count; r++, left = r < receipts.Count ? receipts[r].Quantity : 0)
            if (left > 0 && receipts[r].Kind != "OH")
                pegs.Add(new MrpPeg(itemId, left, receipts[r].Kind, receipts[r].Doc, receipts[r].Source, receipts[r].Date.Date, "FREE", null, null, "Chưa gắn nhu cầu nào", receipts[r].Date.Date));
    }

    /// <summary>
    /// Nhắc điều chỉnh: chạy lại diễn biến tồn, mỗi chứng từ đang có chỉ đưa vào đúng lúc tồn xuống dưới mức an toàn. Ngày phải đưa vào là ngày nên đổi; chứng từ không
    /// phải đưa vào là không còn cần; chứng từ cuối cùng đưa vào mà sau đó luôn dư là nên giảm.
    /// </summary>
    private static void Advise(List<MrpAdvice> result, MrpAdviceRule rule, MrpItem it, decimal safety, DateTime start, DateTime end, Func<DateTime, DateTime> bucketOf,
        List<MrpFlow> supplies, List<MrpFlow> demands, IEnumerable<MrpFlow> later, List<(DateTime Date, decimal Quantity, bool Cell)> proposed)
    {
        // Ngày người dùng đổi được là ngày ghi trên lệnh, không phải ngày xong theo lịch công đoạn.
        var firm = supplies.Where(CanAdjust).Select(s => s.Due is DateTime due ? s with { Date = due } : s).OrderBy(s => bucketOf(s.Date)).ThenBy(s => s.Date).ToList();
        if (firm.Count == 0) return;
        var needs = demands.Select(d => (Date: bucketOf(d.Date), Flow: d)).Concat(later.Select(d => (Date: d.Date.Date, Flow: d)))
            .OrderBy(x => x.Date).ThenBy(x => x.Flow.Date).ToLookup(x => x.Date, x => x.Flow);
        var other = supplies.Where(s => !CanAdjust(s)).ToLookup(s => bucketOf(s.Date), s => s.Quantity);
        var plans = proposed.ToLookup(p => p.Date);
        var balance = it.OnHand;
        var next = 0;
        var spare = 0m;   // tồn thấp nhất kể từ khi đưa chứng từ gần nhất vào
        var last = needs.Select(g => g.Key).DefaultIfEmpty(end).Max();
        if (last < end) last = end;
        string Until() => $"hết ngày {last:dd'/'MM'/'yyyy}";

        void Draw(DateTime date, MrpFlow? need)
        {
            while (balance < safety && next < firm.Count)
            {
                var f = firm[next];
                if (date <= end && rule.Horizon is int h && (f.Date.Date - date).Days > h) return;
                var why = need is null ? balance < 0 ? "bù phần đang thiếu" : "giữ đủ tồn tối thiểu" : $"cần cho {need.Source} ngày {need.Date:dd'/'MM'/'yyyy}";
                next++;
                balance += f.Quantity;
                spare = balance;
                var old = f.Date.Date;
                var to = need is null ? date : need.Date.Date < start ? start : need.Date.Date;
                if (old < start)
                    result.Add(new(it.ItemId, bucketOf(to) > start ? "out" : "overdue", f.Kind, f.Doc!.Value, f.Line!.Value, f.Quantity, f.Quantity, old, to,
                        $"Đã quá ngày {old:dd'/'MM'/'yyyy} mà chưa xong; {why}"));
                else if (bucketOf(old) != date && Math.Abs((to - old).Days) is > 0 and var gap && gap >= rule.Tolerance)
                    result.Add(new(it.ItemId, to < old ? "in" : "out", f.Kind, f.Doc!.Value, f.Line!.Value, f.Quantity, f.Quantity, old, to, char.ToUpper(why[0]) + why[1..]));
            }
        }

        foreach (var date in needs.Select(g => g.Key).Concat(other.Select(g => g.Key)).Concat(plans.Select(g => g.Key)).Append(start).Distinct().Order())
        {
            balance += other[date].Sum() + plans[date].Where(p => p.Cell).Sum(p => p.Quantity);
            Draw(date, null);
            foreach (var n in needs[date])
            {
                balance -= n.Quantity;
                Draw(date, n);
            }
            spare = Math.Min(spare, balance);
            balance += plans[date].Where(p => !p.Cell).Sum(p => p.Quantity);
        }

        if (next > 0 && spare > safety)
        {
            var f = firm[next - 1];
            var total = f.Total ?? f.Quantity;
            var less = Math.Min(f.Quantity, total - LotSize(Math.Max(total - (spare - safety), 0), it.MinOrderQty, it.OrderMultiple));
            if (less > 0 && less < f.Quantity)
                result.Add(new(it.ItemId, "reduce", f.Kind, f.Doc!.Value, f.Line!.Value, f.Quantity, f.Quantity - less, f.Date.Date, null,
                    $"Dư {spare - safety:0.###} so với nhu cầu đến {Until()}"));
        }
        foreach (var f in firm.Skip(next))
            result.Add(new(it.ItemId, "cancel", f.Kind, f.Doc!.Value, f.Line!.Value, f.Quantity, 0, f.Date.Date, null, $"Tồn kho và nguồn khác đã đủ cho nhu cầu đến {Until()}"));
    }
}
