namespace ScarletSails.Erp.Api.Domain;

/// <summary>
/// Theo dõi nộp thuế: nghĩa vụ từng kỳ (số phải nộp, hạn nộp) đối trừ với tiền đã nộp theo thứ tự hạn nộp sớm trước.
/// Tiền chậm nộp (ước tính) = số nộp chậm × 0,03% × số ngày, số ngày tính từ ngày tiếp theo hạn nộp đến ngày liền kề trước ngày nộp;
/// phần còn nợ tạm tính đến hết ngày xem.
/// </summary>
public static class TaxDebtRules
{
    public const decimal LateRatePerDay = 0.0003m;

    public sealed record Obligation(string Period, DateTime PeriodEnd, DateTime Due, decimal Amount);

    /// <summary>Tiền nộp (dương) hoặc được hoàn (âm) vào một ngày.</summary>
    public sealed record Payment(DateTime Date, decimal Amount);

    public sealed record Settled(string Period, DateTime PeriodEnd, DateTime Due, decimal Amount, decimal Paid, decimal PaidLate, DateTime? LastPaid,
        int LateDays, decimal Interest, decimal Unpaid, int OverdueDays, decimal AccruingInterest);

    public sealed record Result(List<Settled> Rows, decimal Advance);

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
        var i = 0;
        decimal advance = 0;
        foreach (var p in pays.Where(p => p.Amount > 0))
        {
            var left = p.Amount;
            while (left > 0 && i < n)
            {
                var take = Math.Min(obs[i].Amount - paid[i], left);
                paid[i] += take;
                left -= take;
                last[i] = p.Date.Date;
                var d = DaysLate(obs[i].Due, p.Date);
                if (d > 0)
                {
                    late[i] += take;
                    interest[i] += Interest(take, d);
                    lateDays[i] = Math.Max(lateDays[i], d);
                }
                if (paid[i] >= obs[i].Amount) i++;
            }
            advance += left;
        }

        var rows = obs.Select((o, k) =>
        {
            var unpaid = o.Amount - paid[k];
            var overdue = unpaid > 0 && asOf.Date > o.Due.Date ? (asOf.Date - o.Due.Date).Days : 0;
            return new Settled(o.Period, o.PeriodEnd, o.Due, o.Amount, paid[k], late[k], last[k], lateDays[k], interest[k], unpaid, overdue, Interest(unpaid, overdue));
        }).ToList();
        return new Result(rows, advance);
    }
}
