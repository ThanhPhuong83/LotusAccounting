namespace ScarletSails.Erp.Api.Domain;

/// <summary>
/// Khế ước vay: lịch trả nợ theo hợp đồng và lãi vay theo dư nợ gốc từng ngày (năm 365 ngày).
/// Quy ước ngày: khoản giải ngân tính lãi từ chính ngày giải ngân; khoản trả gốc không tính lãi từ chính ngày trả.
/// </summary>
public static class LoanRules
{
    public const int DaysInYear = 365;

    public static readonly string[] Methods = ["none", "bullet", "equal_principal", "annuity", "custom"];

    /// <summary>Một kỳ của lịch trả nợ nhập tay (theo ngân hàng).</summary>
    public sealed record ScheduleRow(DateTime DueDate, decimal Principal, decimal Interest, string? Note = null);

    /// <param name="Interest">Lãi dự kiến của kỳ (dư nợ đầu kỳ × lãi suất × số ngày / 365; trả góp đều: dư nợ × lãi suất / 12).</param>
    public sealed record Installment(int Seq, DateTime DueDate, decimal Opening, decimal Principal, decimal Interest, decimal Closing)
    {
        public decimal Payment => Principal + Interest;
    }

    /// <summary>
    /// Phần dư nợ gốc dài hạn tại ngày báo cáo (B01 — vay và nợ thuê tài chính dài hạn [338]): gốc đến hạn trả sau 12 tháng kể từ ngày báo cáo.
    /// Có lịch trả nợ → tổng gốc các kỳ đến hạn sau 12 tháng, không vượt dư nợ (trả trước hạn coi như trả các kỳ cuối). Không có lịch → cả dư nợ
    /// là dài hạn nếu ngày đáo hạn sau 12 tháng, ngược lại ngắn hạn. Không có cả lịch lẫn ngày đáo hạn → null (không xác định — xếp ngắn hạn).
    /// </summary>
    public static decimal? LongTermPortion(decimal outstanding, IReadOnlyList<Installment> plan, DateTime? maturity, DateTime asOf)
    {
        if (outstanding <= 0) return 0;
        var cut = asOf.Date.AddMonths(12);
        if (plan.Count > 0) return Math.Min(outstanding, plan.Where(i => i.DueDate.Date > cut).Sum(i => i.Principal));
        if (maturity is DateTime m) return m.Date > cut ? outstanding : 0;
        return null;
    }

    /// <summary>Ngày trả kỳ thứ k: cùng ngày trong tháng (ngày trả nợ hoặc ngày vay), tháng ngắn thì lấy ngày cuối tháng.</summary>
    public static DateTime DueDate(DateTime start, int k, int? paymentDay)
    {
        var m = new DateTime(start.Year, start.Month, 1).AddMonths(k);
        var day = Math.Min(paymentDay ?? start.Day, DateTime.DaysInMonth(m.Year, m.Month));
        return new DateTime(m.Year, m.Month, day);
    }

    /// <summary>
    /// Lịch trả nợ: bullet = trả gốc một lần cuối kỳ, lãi hằng tháng; equal_principal = gốc chia đều, lãi trên dư nợ giảm dần;
    /// annuity = tổng gốc + lãi bằng nhau mỗi tháng. Làm tròn đồng; kỳ cuối nhận phần lẻ để trả hết gốc.
    /// </summary>
    public static List<Installment> Schedule(decimal principal, decimal ratePct, DateTime start, int months, int? paymentDay, string method,
        int decimals = 0)
    {
        decimal R(decimal v) => decimal.Round(v, decimals, MidpointRounding.AwayFromZero);
        if (principal <= 0 || months <= 0 || method == "none") return [];
        var list = new List<Installment>();
        var balance = principal;
        var prev = start.Date;
        var r = ratePct / 100m / 12m;
        decimal annuity = 0;
        if (method == "annuity")
            annuity = r == 0 ? principal / months : R(principal * r / (1 - (decimal)Math.Pow(1 + (double)r, -months)));
        var equal = R(principal / months);
        for (var k = 1; k <= months; k++)
        {
            var due = DueDate(start, k, paymentDay);
            var last = k == months;
            decimal interest, pay;
            if (method == "annuity")
            {
                interest = R(balance * r);
                pay = last ? balance : Math.Min(balance, R(annuity) - interest);
            }
            else
            {
                interest = R(balance * ratePct / 100m * (due - prev).Days / DaysInYear);
                pay = method == "bullet" ? (last ? balance : 0) : last ? balance : Math.Min(balance, equal);
            }
            list.Add(new Installment(k, due, balance, pay, interest, balance - pay));
            balance -= pay;
            prev = due;
        }
        return list;
    }

    /// <summary>
    /// Lãi của khoảng [from, to] trên dư nợ gốc từng ngày: dư nợ ngày d = dư đầu + mọi thay đổi (giải ngân +, trả gốc −) có ngày ≤ d.
    /// </summary>
    /// <param name="decimals">Số lẻ của loại tiền khế ước (VND 0, USD 2…).</param>
    public static decimal Interest(decimal openingBalance, IEnumerable<(DateTime Date, decimal Change)> changes, DateTime from, DateTime to, decimal ratePct,
        int decimals = 0)
    {
        if (to < from || ratePct <= 0) return 0;
        var byDay = changes.Where(c => c.Date.Date <= to.Date).GroupBy(c => c.Date.Date).ToDictionary(g => g.Key, g => g.Sum(c => c.Change));
        var balance = openingBalance + byDay.Where(c => c.Key < from.Date).Sum(c => c.Value);
        decimal sum = 0;
        for (var d = from.Date; d <= to.Date; d = d.AddDays(1))
        {
            balance += byDay.GetValueOrDefault(d);
            if (balance > 0) sum += balance;
        }
        return decimal.Round(sum * ratePct / 100m / DaysInYear, decimals, MidpointRounding.AwayFromZero);
    }

    // ---------------------------------------------------------------- lãi quá hạn

    /// <summary>Lãi suất quá hạn mặc định = 150% lãi suất trong hạn (mức thường ghi trong hợp đồng tín dụng).</summary>
    public const decimal DefaultOverdueFactor = 1.5m;

    public static decimal OverdueRate(decimal ratePct, decimal? overdueRatePct) => overdueRatePct ?? decimal.Round(ratePct * DefaultOverdueFactor, 4);

    /// <summary>Phần lãi suất tính thêm trên gốc quá hạn (lãi trong hạn đã tính trên toàn bộ dư nợ gốc khi trích lãi).</summary>
    public static decimal Surcharge(decimal ratePct, decimal? overdueRatePct) => Math.Max(0, OverdueRate(ratePct, overdueRatePct) - ratePct);

    /// <summary>
    /// Gốc quá hạn tại ngày d theo lịch: gốc các kỳ có hạn trả trước ngày d (quá hạn từ ngày sau hạn) trừ gốc đã trả luỹ kế đến hết ngày d
    /// (trả trong ngày thì ngày đó hết quá hạn). repaidBefore: gốc đã trả trước mọi khoản trong repayments (vd trước ngày dùng phần mềm).
    /// </summary>
    public static decimal OverdueOn(DateTime d, IReadOnlyList<Installment> plan, decimal repaidBefore, IReadOnlyList<(DateTime Date, decimal Amount)> repayments)
    {
        var due = plan.Where(i => i.DueDate.Date < d.Date).Sum(i => i.Principal);
        var paid = repaidBefore + repayments.Where(r => r.Date.Date <= d.Date).Sum(r => r.Amount);
        return Math.Max(0, due - paid);
    }

    /// <summary>Dư nợ gốc hết ngày d (dư đầu + thay đổi có ngày ≤ d).</summary>
    public static decimal BalanceOn(DateTime d, decimal openingBalance, IEnumerable<(DateTime Date, decimal Change)> changes)
        => openingBalance + changes.Where(c => c.Date.Date <= d.Date).Sum(c => c.Change);

    /// <summary>Lãi trên gốc quá hạn của khoảng [from, to]: tổng gốc quá hạn từng ngày × lãi suất / 365.</summary>
    public static decimal PenaltyInterest(Func<DateTime, decimal> overdueOn, DateTime from, DateTime to, decimal ratePct, int decimals = 0)
    {
        if (to < from || ratePct <= 0) return 0;
        decimal sum = 0;
        for (var d = from.Date; d <= to.Date; d = d.AddDays(1)) sum += Math.Max(0, overdueOn(d));
        return decimal.Round(sum * ratePct / 100m / DaysInYear, decimals, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// Hàm gốc quá hạn theo ngày của một khế ước: có lịch → theo kỳ trả; không lịch mà có ngày đáo hạn → sau đáo hạn cả dư nợ là quá hạn; còn lại 0.
    /// changes: giải ngân (+) / trả gốc (−) trên sổ; repaidBefore: gốc đã trả trước ngày dùng phần mềm.
    /// </summary>
    public static Func<DateTime, decimal> OverdueFunc(IReadOnlyList<Installment> plan, DateTime? maturity, decimal openingBalance, decimal repaidBefore,
        IReadOnlyList<(DateTime Date, decimal Change)> changes)
    {
        if (plan.Count > 0)
        {
            var repayments = changes.Where(c => c.Change < 0).Select(c => (c.Date, -c.Change)).ToList();
            return d => OverdueOn(d, plan, repaidBefore, repayments);
        }
        if (maturity is DateTime m) return d => d.Date > m.Date ? Math.Max(0, BalanceOn(d, openingBalance, changes)) : 0;
        return _ => 0;
    }

    /// <summary>Ngày bắt đầu quá hạn của khoản gốc quá hạn sớm nhất còn chưa trả (ngày sau hạn trả), null = không quá hạn.</summary>
    public static DateTime? OverdueSince(Func<DateTime, decimal> overdueOn, DateTime from, DateTime asOf)
    {
        if (overdueOn(asOf) <= 0) return null;
        var d = asOf.Date;
        while (d > from.Date && overdueOn(d.AddDays(-1)) > 0) d = d.AddDays(-1);
        return d;
    }

    // ---------------------------------------------------------------- lãi chậm trả trên tiền lãi

    /// <summary>Trần lãi chậm trả trên tiền lãi chậm trả (%/năm) theo quy định cho vay của tổ chức tín dụng.</summary>
    public const decimal MaxLateInterestRate = 10m;

    /// <summary>
    /// Tiền lãi theo lịch còn phải trả của từng kỳ (cùng thứ tự với plan): kỳ có hạn trả trước ngày bắt đầu dùng phần mềm coi như đã trả;
    /// tiền lãi đã trả luỹ kế trừ dần từ kỳ sớm nhất.
    /// </summary>
    public static decimal[] InterestLeft(IReadOnlyList<Installment> plan, DateTime companyStart, decimal paid)
    {
        var left = new decimal[plan.Count];
        for (var k = 0; k < plan.Count; k++)
        {
            if (plan[k].DueDate.Date < companyStart.Date) continue;
            var take = Math.Min(plan[k].Interest, Math.Max(0, paid));
            paid -= take;
            left[k] = plan[k].Interest - take;
        }
        return left;
    }

    /// <summary>
    /// Tiền lãi quá hạn tại ngày d: lãi theo lịch của các kỳ có hạn trả trước ngày d (từ ngày dùng phần mềm) trừ tiền lãi đã trả luỹ kế đến hết ngày d
    /// (trả trong ngày thì ngày đó hết quá hạn). Lãi chậm trả = tổng số này từng ngày × lãi suất chậm trả / 365 (PenaltyInterest).
    /// </summary>
    public static decimal OverdueInterestOn(DateTime d, IReadOnlyList<Installment> plan, DateTime companyStart, IReadOnlyList<(DateTime Date, decimal Amount)> paid)
    {
        var due = plan.Where(i => i.DueDate.Date < d.Date && i.DueDate.Date >= companyStart.Date).Sum(i => i.Interest);
        return Math.Max(0, due - paid.Where(p => p.Date.Date <= d.Date).Sum(p => p.Amount));
    }

    /// <summary>
    /// Kỳ trả lãi của khế ước KHÔNG có lịch trả nợ (chỉ ngày đáo hạn) — để tính tiền lãi đến hạn chưa trả / lãi chậm trả trên tiền lãi:
    /// có ngày trả lãi → hằng tháng vào ngày đó (kỳ [ngày trả trước, ngày trả) ), kỳ cuối đến hạn ngày đáo hạn; không có → một kỳ, đến hạn ngày đáo hạn.
    /// Tiền lãi của kỳ = lãi trên dư nợ gốc thực tế từng ngày (Interest). Gốc của các kỳ = 0 (gốc quá hạn sau đáo hạn tính ở OverdueFunc).
    /// Không có ngày đáo hạn hoặc lãi suất 0 → rỗng.
    /// </summary>
    public static List<Installment> InterestDues(DateTime start, DateTime? maturity, int? paymentDay, decimal openingBalance,
        IReadOnlyList<(DateTime Date, decimal Change)> changes, decimal ratePct, int decimals = 0)
    {
        if (maturity is not DateTime end || ratePct <= 0 || end.Date <= start.Date) return [];
        var dues = new List<DateTime>();
        if (paymentDay is int)
            for (var k = 0; k <= 1200; k++)   // k = 0: ngày trả lãi ngay trong tháng vay (vay 10/01, trả lãi ngày 25 → 25/01)
            {
                var d = DueDate(start, k, paymentDay);
                if (d <= start.Date) continue;
                if (d >= end.Date) break;
                dues.Add(d);
            }
        dues.Add(end.Date);
        var list = new List<Installment>();
        var prev = start.Date;
        foreach (var d in dues)
        {
            list.Add(new Installment(list.Count + 1, d, 0, 0, Interest(openingBalance, changes, prev, d.AddDays(-1), ratePct, decimals), 0));
            prev = d;
        }
        return list;
    }

    /// <summary>Lịch nhập tay → các kỳ (dư nợ đầu / cuối kỳ tính từ số tiền vay trừ gốc luỹ kế).</summary>
    public static List<Installment> FromRows(decimal amount, IEnumerable<ScheduleRow> rows)
    {
        var list = new List<Installment>();
        var balance = amount;
        var k = 0;
        foreach (var r in rows.OrderBy(r => r.DueDate))
        {
            list.Add(new Installment(++k, r.DueDate.Date, balance, r.Principal, r.Interest, balance - r.Principal));
            balance -= r.Principal;
        }
        return list;
    }

    /// <summary>Kiểm lịch nhập tay: 1–600 kỳ, ngày tăng dần không trùng, số tiền không âm, có gốc hoặc lãi; trả thông báo lỗi đầu tiên hoặc null.</summary>
    public static string? ValidateRows(IReadOnlyList<ScheduleRow> rows, int decimals = 0)
    {
        if (rows.Count is < 1 or > 600) return "Lịch trả nợ có từ 1 đến 600 kỳ.";
        for (var i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            if (r.Principal < 0 || r.Interest < 0) return $"Kỳ {i + 1}: số tiền không được âm.";
            if (r.Principal + r.Interest == 0) return $"Kỳ {i + 1}: chưa có số gốc hoặc lãi.";
            if (decimal.Round(r.Principal, decimals) != r.Principal || decimal.Round(r.Interest, decimals) != r.Interest)
                return decimals == 0 ? $"Kỳ {i + 1}: số tiền VND không có số lẻ." : $"Kỳ {i + 1}: số tiền tối đa {decimals} số lẻ.";
            if (i > 0 && r.DueDate.Date <= rows[i - 1].DueDate.Date) return $"Kỳ {i + 1}: ngày trả phải sau kỳ trước ({rows[i - 1].DueDate:dd'/'MM'/'yyyy}).";
        }
        return null;
    }

    /// <summary>Kỳ đã đến hạn mà gốc trả luỹ kế thực tế chưa đủ gốc theo lịch luỹ kế → số gốc quá hạn.</summary>
    public static decimal OverduePrincipal(IReadOnlyList<Installment> plan, decimal repaid, DateTime asOf)
        => Math.Max(0, plan.Where(i => i.DueDate.Date < asOf.Date).Sum(i => i.Principal) - repaid);
}
