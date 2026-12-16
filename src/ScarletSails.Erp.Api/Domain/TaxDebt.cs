namespace ScarletSails.Erp.Api.Domain;

/// <summary>
/// Theo dõi nộp thuế: nghĩa vụ từng kỳ (số phải nộp, hạn nộp) đối trừ với tiền đã nộp. Tiền đã ghi kỳ trừ đúng kỳ; chưa ghi kỳ thì nộp trước
/// <see cref="NoAutoFrom"/> trừ theo hạn nộp sớm trước, nộp từ ngày đó để riêng chờ ghi kỳ.
/// Tiền chậm nộp (ước tính) = số nộp chậm × 0,03% × số ngày, số ngày tính từ ngày tiếp theo hạn nộp đến ngày liền kề trước ngày nộp;
/// phần còn nợ tạm tính đến hết ngày xem.
/// </summary>
public static class TaxDebtRules
{
    public const decimal LateRatePerDay = 0.0003m;

    /// <summary>
    /// Từ ngày này tiền nộp thuế không tự trừ vào khoản đến hạn sớm nhất: nộp theo mã khoản phải nộp người nộp thuế chọn, không có mã thì chờ người nộp thuế chọn
    /// (Điều 14 Luật Quản lý thuế 108/2025/QH15, Điều 42 Thông tư 89/2026/TT-BTC). Trước đó theo thứ tự thanh toán ở Điều 57 Luật 38/2019/QH14.
    /// </summary>
    public static readonly DateTime NoAutoFrom = new(2026, 7, 1);

    /// <param name="Key">Khoá kỳ (<see cref="PeriodKey"/>) để ghép với tiền nộp đã ghi kỳ.</param>
    public sealed record Obligation(string Period, DateTime PeriodEnd, DateTime Due, decimal Amount, string? Key = null);

    /// <summary>Tiền nộp (dương) hoặc được hoàn (âm) vào một ngày.</summary>
    /// <param name="Key">Kỳ người nộp đã ghi trên chứng từ (243); trống = trừ vào kỳ có hạn nộp sớm nhất trước.</param>
    /// <param name="Hold">Chưa ghi kỳ và không được tự trừ (nộp từ <see cref="NoAutoFrom"/>): để riêng ở <see cref="Result.Unassigned"/>.</param>
    public sealed record Payment(DateTime Date, decimal Amount, string? Key = null, bool Hold = false);

    public sealed record Settled(string Period, DateTime PeriodEnd, DateTime Due, decimal Amount, decimal Paid, decimal PaidLate, DateTime? LastPaid,
        int LateDays, decimal Interest, decimal Unpaid, int OverdueDays, decimal AccruingInterest, string? Key = null);

    /// <param name="Unassigned">Tiền đã nộp chưa ghi kỳ, chưa trừ vào kỳ nào.</param>
    public sealed record Result(List<Settled> Rows, decimal Advance, decimal Unassigned = 0);

    /// <summary>Phần tiền nộp chưa ghi kỳ của một chứng từ.</summary>
    public sealed record HeldPayment(long VoucherId, DateTime Date, decimal Amount);

    public sealed record PeriodSuggestion(long VoucherId, string Key, DateTime Due, decimal Amount);

    /// <summary>
    /// Gợi ý ghi kỳ cho tiền nộp chưa ghi kỳ: chứng từ nộp trước vào kỳ còn nợ có hạn sớm nhất trước, tối đa <paramref name="limit"/> (số chưa ghi kỳ còn lại của
    /// loại thuế). Chỉ là gợi ý — kế toán đối chiếu với khoản đã chọn lúc nộp rồi mới ghi.
    /// </summary>
    public static List<PeriodSuggestion> SuggestPeriods(IEnumerable<Settled> rows, IEnumerable<HeldPayment> held, decimal limit)
    {
        var open = rows.Where(r => r.Unpaid > 0 && r.Key is not null).OrderBy(r => r.Due).ThenBy(r => r.PeriodEnd).Select(r => (Row: r, Left: r.Unpaid)).ToList();
        var list = new List<PeriodSuggestion>();
        foreach (var h in held.OrderBy(h => h.Date).ThenBy(h => h.VoucherId))
        {
            var left = Math.Min(h.Amount, limit);
            limit -= Math.Max(0, left);
            for (var i = 0; i < open.Count && left > 0; i++)
            {
                var take = Math.Min(left, open[i].Left);
                if (take <= 0) continue;
                open[i] = (open[i].Row, open[i].Left - take);
                left -= take;
                // Hai dòng cùng kỳ (quyết toán TNDN: phần tạm nộp thiếu và phần còn lại) ghi gộp một dòng.
                var same = list.FindIndex(x => x.VoucherId == h.VoucherId && x.Key == open[i].Row.Key);
                if (same >= 0) list[same] = list[same] with { Amount = list[same].Amount + take };
                else list.Add(new(h.VoucherId, open[i].Row.Key!, open[i].Row.Due, take));
            }
        }
        return list;
    }

    /// <summary>Khoá kỳ tính thuế: M tháng, Q quý, Y quyết toán năm, D từng lần phát sinh, O số dư đầu kỳ + ngày cuối kỳ.</summary>
    public static string PeriodKey(char type, DateTime end) => $"{type}:{end:yyyy-MM-dd}";

    public static string PeriodLabel(char type, DateTime end) => type switch
    {
        'M' => $"Tháng {end.Month:00}/{end.Year}",
        'Q' => $"Quý {(end.Month + 2) / 3}/{end.Year}",
        'Y' => $"Quyết toán năm {end.Year}",
        'O' => "Số dư đầu kỳ",
        _ => $"Phát sinh {end:dd'/'MM'/'yyyy}",
    };

    /// <summary>
    /// Hạn nộp thuế nhà thầu nước ngoài do bên Việt Nam khấu trừ, nộp thay (chưa lùi ngày nghỉ): khai từng lần phát sinh — ngày thứ 10 kể từ ngày sau ngày phát
    /// sinh; đăng ký khai theo tháng — ngày 20 tháng sau (Luật Quản lý thuế 108/2025/QH15, Nghị định 252/2026/NĐ-CP).
    /// </summary>
    public static (char Type, DateTime End, DateTime Due) ContractorPeriod(DateTime d, bool monthly)
    {
        if (!monthly) return ('D', d.Date, d.Date.AddDays(10));
        var next = new DateTime(d.Year, d.Month, 1).AddMonths(1);
        return ('M', next.AddDays(-1), next.AddDays(19));
    }

    /// <summary>Số ngày chậm nộp khi nộp vào ngày paidOn cho hạn due (từ due + 1 đến paidOn − 1).</summary>
    public static int DaysLate(DateTime due, DateTime paidOn) => Math.Max(0, (paidOn.Date - due.Date).Days - 1);

    public static decimal Interest(decimal amount, int days) => decimal.Round(amount * LateRatePerDay * days, 0, MidpointRounding.AwayFromZero);

    /// <summary>Hạn nộp số thuế TNDN còn phải nộp theo quyết toán năm: ngày cuối cùng của tháng thứ 3 kể từ khi kết thúc năm (chưa lùi ngày nghỉ).</summary>
    public static DateTime CitSettlementDue(int year) => new(year + 1, 3, 31);

    /// <summary>Hạn tạm nộp TNDN quý 4 của năm: ngày 30 tháng đầu năm sau (chưa lùi ngày nghỉ).</summary>
    public static DateTime CitQ4Due(int year) => new(year + 1, 1, 30);

    /// <summary>
    /// Phần quyết toán TNDN năm thuộc diện tạm nộp thiếu: tổng tạm nộp 4 quý (<paramref name="quarterly"/> — số ghi nhận các quý) phải ít nhất
    /// <paramref name="minPercent"/>% số phải nộp cả năm (quý + <paramref name="settlement"/> chênh lệch quyết toán); phần thiếu (tối đa bằng số quyết toán
    /// phải nộp thêm) tính tiền chậm nộp từ ngày tiếp theo hạn tạm nộp quý 4. Số quý chưa nộp đã tự tính chậm nộp theo hạn của quý.
    /// </summary>
    public static decimal CitPrepayShortfall(decimal quarterly, decimal settlement, decimal minPercent)
    {
        if (settlement <= 0) return 0;
        var required = decimal.Round((quarterly + settlement) * minPercent / 100m, 0, MidpointRounding.AwayFromZero);
        return Math.Min(settlement, Math.Max(0, required - quarterly));
    }

    public static Result Settle(IEnumerable<Obligation> obligations, IEnumerable<Payment> payments, DateTime asOf)
    {
        var all = obligations.ToList();
        var obs = all.Where(o => o.Amount > 0).OrderBy(o => o.Due).ThenBy(o => o.PeriodEnd).ToList();
        // Kỳ phát sinh âm (điều chỉnh giảm số đã kê khai) coi như một khoản được trừ vào ngày cuối kỳ đó.
        var flows = payments.Where(p => p.Date.Date <= asOf.Date)
            .Concat(all.Where(o => o.Amount < 0).Select(o => new Payment(o.PeriodEnd, -o.Amount)))
            .Where(p => p.Amount != 0).OrderBy(p => p.Date).ToList();
        // Tiền được hoàn trả lại (âm) trừ vào các lần nộp trước đó, lần gần nhất trước.
        var pays = new List<Payment>();
        foreach (var f in flows)
        {
            if (f.Amount > 0) { pays.Add(f); continue; }
            var back = -f.Amount;
            for (var k = pays.Count - 1; k >= 0 && back > 0; k--)
            {
                var take = Math.Min(pays[k].Amount, back);
                pays[k] = pays[k] with { Amount = pays[k].Amount - take };
                back -= take;
            }
        }

        var n = obs.Count;
        var paid = new decimal[n];
        var late = new decimal[n];
        var interest = new decimal[n];
        var lateDays = new int[n];
        var last = new DateTime?[n];
        decimal advance = 0;
        decimal Take(int i, decimal left, DateTime on)
        {
            var take = Math.Min(obs[i].Amount - paid[i], left);
            if (take <= 0) return 0;
            paid[i] += take;
            if (last[i] is not DateTime l || on.Date > l) last[i] = on.Date;
            var d = DaysLate(obs[i].Due, on);
            if (d > 0)
            {
                late[i] += take;
                interest[i] += Interest(take, d);
                lateDays[i] = Math.Max(lateDays[i], d);
            }
            return take;
        }
        var unassigned = pays.Where(p => p is { Hold: true, Key: null }).Sum(p => p.Amount);
        pays.RemoveAll(p => p is { Hold: true, Key: null });
        // Tiền nộp đã ghi kỳ trừ đúng kỳ đó trước; nộp thừa của kỳ chuyển sang kỳ có hạn sớm nhất còn nợ. Ghi cho kỳ chưa có số phải nộp → giữ là nộp trước.
        var rest = new List<Payment>();
        foreach (var p in pays.Where(p => p.Amount > 0))
        {
            if (p.Key is null) { rest.Add(p); continue; }
            var left = p.Amount;
            var found = false;
            for (var i = 0; i < n && left > 0; i++)
                if (obs[i].Key == p.Key) { found = true; left -= Take(i, left, p.Date); }
            if (left <= 0) continue;
            if (found) rest.Add(p with { Amount = left });
            else advance += left;
        }
        foreach (var p in rest)
        {
            var left = p.Amount;
            for (var i = 0; i < n && left > 0; i++) left -= Take(i, left, p.Date);
            advance += left;
        }

        var rows = obs.Select((o, k) =>
        {
            var unpaid = o.Amount - paid[k];
            var overdue = unpaid > 0 && asOf.Date > o.Due.Date ? (asOf.Date - o.Due.Date).Days : 0;
            return new Settled(o.Period, o.PeriodEnd, o.Due, o.Amount, paid[k], late[k], last[k], lateDays[k], interest[k], unpaid, overdue, Interest(unpaid, overdue), o.Key);
        }).ToList();
        return new Result(rows, advance, unassigned);
    }
}
