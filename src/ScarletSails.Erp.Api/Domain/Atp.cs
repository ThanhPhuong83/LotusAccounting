namespace ScarletSails.Erp.Api.Domain;

/// <summary>
/// Một luồng hàng của mặt hàng cho kiểm tra khả năng đáp ứng (156): Quantity dương; In = nguồn sẽ nhập (đơn mua còn phải nhận, thành phẩm lệnh sản xuất,
/// nhập kho ngày sau…), ngược lại là nhu cầu sẽ xuất (đơn bán còn phải giao, NVL lệnh sản xuất, xuất kho ngày sau). Ref = dòng đơn bán (để biết dòng nào
/// đáp ứng được); Warehouse = kho của luồng hàng (null = chưa ghi kho, chỉ tính ở mức cả đơn vị); Priority = thứ tự giữa các nhu cầu cùng ngày (nhỏ được giao trước).
/// </summary>
public sealed record AtpFlow(DateTime Date, decimal Quantity, bool In, string Kind, string Source, long? Ref = null, long Priority = 0, int? Warehouse = null);

/// <summary>Dòng diễn biến: tồn dự kiến sau luồng hàng và số còn hứa giao được vào ngày đó (không lấy phần đã cam kết cho nhu cầu sau).</summary>
public sealed record AtpPoint(DateTime Date, string Kind, string Source, decimal In, decimal Out, decimal Balance, decimal Available, long? Ref);

/// <summary>Phân bổ cho một nhu cầu có Ref: số giao được đúng ngày, ngày đủ hàng (null = trong các nguồn đã có không đủ).</summary>
public sealed record AtpAllocation(long Ref, DateTime Date, decimal Quantity, decimal OnTime, DateTime? FullDate)
{
    public decimal Short => Quantity - OnTime;
}

/// <summary>Kết quả kiểm một số lượng cần vào một ngày: số hứa giao được ngày đó, ngày sớm nhất đủ cả số lượng (null = chưa có nguồn đủ).</summary>
public sealed record AtpCheck(DateTime Date, decimal Available, DateTime? EarliestDate)
{
    public bool Ok(decimal quantity) => Available >= quantity;
}

/// <summary>
/// Khả năng đáp ứng (available-to-promise): tồn hiện có (đến hết ngày tính) cộng nguồn đã có, trừ nhu cầu đã cam kết, theo ngày. Luồng hàng trước ngày tính
/// coi như vào ngày tính (đơn bán quá hạn giao là cần ngay). Tồn cuối ngày B(t); số hứa giao được vào ngày d = min(B(t), t ≥ d) — không lấy hàng mà nhu
/// cầu sau đã cam kết, kể cả khi hàng đang có. Phân bổ cho đơn bán: theo ngày, mỗi ngày nhận hàng về trước rồi giao phần còn nợ của các ngày trước
/// (đến trước giao trước), sau đó nhu cầu trong ngày theo Priority.
/// </summary>
public static class Atp
{
    private static decimal R3(decimal v) => decimal.Round(v, 3, MidpointRounding.AwayFromZero);

    private static List<AtpFlow> Sorted(DateTime start, IEnumerable<AtpFlow> flows) => flows
        .Where(f => f.Quantity > 0)
        .Select(f => f.Date.Date < start.Date ? f with { Date = start.Date } : f with { Date = f.Date.Date })
        .OrderBy(f => f.Date).ThenBy(f => f.In ? 0 : 1).ThenBy(f => f.Priority).ThenBy(f => f.Ref ?? 0)
        .ToList();

    /// <summary>Tồn cuối từng ngày có luồng hàng (luôn có ngày tính).</summary>
    public static List<(DateTime Date, decimal Balance)> Daily(decimal onHand, DateTime start, IEnumerable<AtpFlow> flows)
    {
        var res = new List<(DateTime Date, decimal Balance)> { (start.Date, onHand) };
        var bal = onHand;
        foreach (var g in Sorted(start, flows).GroupBy(f => f.Date))
        {
            bal += g.Sum(f => f.In ? f.Quantity : -f.Quantity);
            if (g.Key == start.Date) res[0] = (start.Date, bal);
            else res.Add((g.Key, bal));
        }
        return res;
    }

    /// <summary>Số hứa giao được vào ngày d theo tồn cuối ngày (không âm).</summary>
    public static decimal AvailableOn(IReadOnlyList<(DateTime Date, decimal Balance)> daily, DateTime d)
    {
        d = d.Date < daily[0].Date ? daily[0].Date : d.Date;
        var min = decimal.MaxValue;
        for (var k = daily.Count - 1; k >= 0; k--)
        {
            min = Math.Min(min, daily[k].Balance);
            if (daily[k].Date <= d) break;
        }
        return R3(Math.Max(0, min));
    }

    /// <summary>Kiểm số lượng cần vào ngày need (nhu cầu thêm, không tranh hàng của nhu cầu đã có).</summary>
    public static AtpCheck Check(decimal onHand, DateTime start, IEnumerable<AtpFlow> flows, DateTime need, decimal quantity)
    {
        var daily = Daily(onHand, start, flows);
        var n = need.Date < start.Date ? start.Date : need.Date;
        var avail = AvailableOn(daily, n);
        DateTime? earliest = avail >= quantity ? n : null;
        if (earliest is null)
            foreach (var (date, _) in daily.Where(x => x.Date > n))
                if (AvailableOn(daily, date) >= quantity) { earliest = date; break; }
        return new AtpCheck(n, avail, earliest);
    }

    /// <summary>Diễn biến từng luồng hàng: tồn dự kiến, số hứa giao được của ngày.</summary>
    public static List<AtpPoint> Timeline(decimal onHand, DateTime start, IEnumerable<AtpFlow> flows)
    {
        var list = Sorted(start, flows);
        var daily = Daily(onHand, start, list);
        var res = new List<AtpPoint>();
        var bal = onHand;
        foreach (var f in list)
        {
            bal += f.In ? f.Quantity : -f.Quantity;
            res.Add(new AtpPoint(f.Date, f.Kind, f.Source, f.In ? f.Quantity : 0, f.In ? 0 : f.Quantity, R3(bal), AvailableOn(daily, f.Date), f.Ref));
        }
        return res;
    }

    /// <summary>Phân bổ nguồn cho các nhu cầu có Ref (đơn bán); nhu cầu không có Ref vẫn chiếm hàng theo thứ tự nhưng không trả về.</summary>
    public static List<AtpAllocation> Allocate(decimal onHand, DateTime start, IEnumerable<AtpFlow> flows)
    {
        var list = Sorted(start, flows);
        var onTime = new decimal[list.Count];
        var full = new DateTime?[list.Count];
        var backlog = new LinkedList<(int Index, decimal Left)>();
        var pool = onHand;
        foreach (var g in list.Select((f, k) => (f, k)).GroupBy(x => x.f.Date))
        {
            pool += g.Where(x => x.f.In).Sum(x => x.f.Quantity);
            // Phần còn nợ của các ngày trước: đến trước giao trước.
            while (backlog.First is { } node && pool > 0)
            {
                var take = Math.Min(pool, node.Value.Left);
                pool -= take;
                if (take < node.Value.Left) { node.Value = (node.Value.Index, node.Value.Left - take); break; }
                full[node.Value.Index] = g.Key;
                backlog.RemoveFirst();
            }
            foreach (var (f, k) in g.Where(x => !x.f.In))
            {
                var take = Math.Max(0, Math.Min(pool, f.Quantity));
                pool -= take;
                onTime[k] = take;
                if (take >= f.Quantity) full[k] = g.Key;
                else backlog.AddLast((k, f.Quantity - take));
            }
        }
        return list.Select((f, k) => (f, k)).Where(x => !x.f.In && x.f.Ref is not null)
            .Select(x => new AtpAllocation(x.f.Ref!.Value, x.f.Date, R3(x.f.Quantity), R3(onTime[x.k]), full[x.k])).ToList();
    }
}

/// <summary>
/// Một kho khác có thể cấp hàng cho dòng đơn bán thiếu ở kho xuất (288): số ngày vận chuyển (null = chưa khai), ngày phải gửi đi để kịp ngày giao,
/// số dư ra được vào ngày đó, ngày sớm nhất đủ hàng ở kho cấp.
/// </summary>
public sealed record AtpSource(int WarehouseId, string WarehouseCode, string WarehouseName, int? PlantId, string? PlantCode, bool SamePlant, int? TransferDays,
    DateTime ShipDate, DateTime ArriveDate, decimal Available, DateTime? EarliestShip, decimal Need)
{
    public bool FullOnTime => Available >= Need && ArriveDate <= DueDate;
    public DateTime DueDate { get; init; }
    /// <summary>Ngày hàng về kho xuất nếu gửi vào ngày sớm nhất đủ hàng.</summary>
    public DateTime? EarliestArrive => EarliestShip?.AddDays(TransferDays ?? 0);
}

public static class AtpSources
{
    /// <summary>Ngày phải gửi để về kịp ngày giao: ngày giao trừ số ngày vận chuyển, không trước hôm nay.</summary>
    public static DateTime ShipDate(DateTime due, int days, DateTime today) => due.Date.AddDays(-days) < today.Date ? today.Date : due.Date.AddDays(-days);

    /// <summary>
    /// Thứ tự gợi ý (theo chiến lược xác nhận đúng hạn): đủ số đúng hạn → về kịp nhiều hơn → cùng nhà máy → về sớm hơn khi đủ → mã kho.
    /// Kho về trễ hạn coi như về kịp 0.
    /// </summary>
    public static List<AtpSource> Rank(IEnumerable<AtpSource> xs)
        => [.. xs.OrderByDescending(x => x.FullOnTime).ThenByDescending(x => x.ArriveDate <= x.DueDate ? Math.Min(x.Available, x.Need) : 0).ThenByDescending(x => x.SamePlant)
            .ThenBy(x => x.EarliestArrive ?? DateTime.MaxValue).ThenBy(x => x.WarehouseCode, StringComparer.Ordinal)];

    /// <summary>
    /// Gợi ý chia phần thiếu sang các kho khác (xuất thẳng từ kho đó): theo thứ tự gợi ý, mỗi kho lấy tối đa số dư ra được vào ngày phải gửi, đến khi đủ
    /// <paramref name="need"/>. Kho trả về trễ hạn (ngày về sau ngày giao) không được gợi ý. Trả về số lượng gợi ý theo kho (chỉ kho có số &gt; 0).
    /// </summary>
    public static Dictionary<int, decimal> Spread(IEnumerable<AtpSource> ranked, decimal need)
    {
        var res = new Dictionary<int, decimal>();
        var left = need;
        foreach (var s in ranked)
        {
            if (left <= 0) break;
            if (s.ArriveDate > s.DueDate || s.Available <= 0) continue;
            var take = Math.Min(left, s.Available);
            res[s.WarehouseId] = take;
            left -= take;
        }
        return res;
    }
}

