namespace ScarletSails.Erp.Api.Domain;

/// <summary>
/// Khế ước vay: lịch trả nợ theo hợp đồng và lãi vay theo dư nợ gốc từng ngày (năm 365 ngày).
/// Quy ước ngày: khoản giải ngân tính lãi từ chính ngày giải ngân; khoản trả gốc không tính lãi từ chính ngày trả.
/// </summary>
public static class LoanRules
{
    public const int DaysInYear = 365;

    public static readonly string[] Methods = ["none", "bullet", "equal_principal", "annuity"];

    /// <param name="Interest">Lãi dự kiến của kỳ (dư nợ đầu kỳ × lãi suất × số ngày / 365; trả góp đều: dư nợ × lãi suất / 12).</param>
    public sealed record Installment(int Seq, DateTime DueDate, decimal Opening, decimal Principal, decimal Interest, decimal Closing)
    {
        public decimal Payment => Principal + Interest;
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
    public static List<Installment> Schedule(decimal principal, decimal ratePct, DateTime start, int months, int? paymentDay, string method)
    {
        if (principal <= 0 || months <= 0 || method == "none") return [];
        var list = new List<Installment>();
        var balance = principal;
        var prev = start.Date;
        var r = ratePct / 100m / 12m;
        decimal annuity = 0;
        if (method == "annuity")
            annuity = r == 0 ? principal / months : decimal.Round(principal * r / (1 - (decimal)Math.Pow(1 + (double)r, -months)), 0, MidpointRounding.AwayFromZero);
        var equal = decimal.Round(principal / months, 0, MidpointRounding.AwayFromZero);
        for (var k = 1; k <= months; k++)
        {
            var due = DueDate(start, k, paymentDay);
            var last = k == months;
            decimal interest, pay;
            if (method == "annuity")
            {
                interest = decimal.Round(balance * r, 0, MidpointRounding.AwayFromZero);
                pay = last ? balance : Math.Min(balance, decimal.Round(annuity, 0) - interest);
            }
            else
            {
                interest = decimal.Round(balance * ratePct / 100m * (due - prev).Days / DaysInYear, 0, MidpointRounding.AwayFromZero);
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
    public static decimal Interest(decimal openingBalance, IEnumerable<(DateTime Date, decimal Change)> changes, DateTime from, DateTime to, decimal ratePct)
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
        return decimal.Round(sum * ratePct / 100m / DaysInYear, 0, MidpointRounding.AwayFromZero);
    }

    /// <summary>Kỳ đã đến hạn mà gốc trả luỹ kế thực tế chưa đủ gốc theo lịch luỹ kế → số gốc quá hạn.</summary>
    public static decimal OverduePrincipal(IReadOnlyList<Installment> plan, decimal repaid, DateTime asOf)
        => Math.Max(0, plan.Where(i => i.DueDate.Date < asOf.Date).Sum(i => i.Principal) - repaid);
}
