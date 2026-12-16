namespace ScarletSails.Erp.Api.Domain;

/// <summary>Agent Dòng tiền: ngày dự kiến thiếu tiền và khoản nhà cung cấp nên trả trước, từ các khoản dự kiến thu, chi của màn Dự báo dòng tiền.</summary>
public static class CashWatchRules
{
    public sealed class Config
    {
        /// <summary>Tồn quỹ tối thiểu muốn giữ.</summary>
        public decimal MinBalance { get; set; }
        /// <summary>Xem trước bao nhiêu ngày.</summary>
        public int Days { get; set; } = 30;
        /// <summary>Lập kế hoạch trả nhà cung cấp, nhắc nợ vay trước bao nhiêu ngày.</summary>
        public int PayDays { get; set; } = 7;
    }

    /// <summary>
    /// Thận trọng hơn màn dự báo: khoản thu quá hạn không coi là thu được ngay, chỉ tính phần khách đã hẹn trả; khoản chưa đến hạn lùi theo số ngày khách thường trả chậm. Khoản chi quá hạn tính là chi hôm nay.
    /// </summary>
    /// <returns>Items: khoản tính vào dự báo; Stuck: khoản phải thu quá hạn chưa tính.</returns>
    public static (List<CashItem> Items, List<CashItem> Stuck) Expected(IEnumerable<CashItem> items, DateTime today, IReadOnlyDictionary<int, int> usualLate, IReadOnlyDictionary<int, (DateTime Date, decimal Amount)> promises)
    {
        var (list, stuck) = (new List<CashItem>(), new List<CashItem>());
        var left = promises.ToDictionary(p => p.Key, p => p.Value.Amount);
        foreach (var i in items.OrderBy(i => i.Date))
        {
            if (!CashForecast.IsInflow(i.Kind)) { list.Add(i.Date < today ? i with { Date = today } : i); continue; }
            var pid = i.PartnerId ?? 0;
            if (i.Date >= today) { list.Add(i.Kind is "ar" or "so" ? i with { Date = i.Date.AddDays(Math.Max(0, usualLate.GetValueOrDefault(pid))) } : i); continue; }
            var take = i.Kind == "ar" ? Math.Min(i.Amount, left.GetValueOrDefault(pid)) : 0;
            if (take > 0)
            {
                left[pid] -= take;
                list.Add(i with { Date = promises[pid].Date < today ? today : promises[pid].Date, Amount = take });
            }
            if (i.Amount > take) stuck.Add(i with { Amount = i.Amount - take });
        }
        return (list, stuck);
    }

    /// <summary>Tồn cuối từng ngày trong <paramref name="days"/> ngày: ngày đầu tiên dưới mức tối thiểu, ngày và số thấp nhất.</summary>
    public static (DateTime? Short, DateTime LowDate, decimal Low) Scan(decimal opening, IEnumerable<CashItem> items, DateTime today, int days, decimal min)
    {
        var net = items.GroupBy(i => i.Date.Date).ToDictionary(g => g.Key, g => g.Sum(i => CashForecast.IsInflow(i.Kind) ? i.Amount : -i.Amount));
        (DateTime? first, var lowDate, var low, var bal) = (null, today, decimal.MaxValue, opening);
        for (var d = today; d < today.AddDays(days); d = d.AddDays(1))
        {
            bal += net.GetValueOrDefault(d);
            if (bal < min) first ??= d;
            if (bal < low) (low, lowDate) = (bal, d);
        }
        return (first, lowDate, low);
    }

    /// <summary>Xét khoản phải trả theo hạn, sớm trước: trả đúng hạn (quá hạn thì hôm nay) trọn khoản nếu sau đó không ngày nào tồn quỹ xuống dưới mức tối thiểu.</summary>
    /// <param name="others">Các khoản thu, chi khác đã dành tiền trước.</param>
    public static List<(CashItem Doc, bool Pay)> PayPlan(decimal opening, IEnumerable<CashItem> others, IEnumerable<CashItem> docs, DateTime today, int days, decimal min)
    {
        var taken = others.ToList();
        return docs.OrderBy(d => d.Date).ThenBy(d => d.Amount).Select(d =>
        {
            taken.Add(d.Date < today ? d with { Date = today } : d);
            var pay = Scan(opening, taken, today, days, min).Short is null;
            if (!pay) taken.RemoveAt(taken.Count - 1);
            return (d, pay);
        }).ToList();
    }
}
