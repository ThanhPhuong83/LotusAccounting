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
    public static string? ValidateRows(IReadOnlyList<ScheduleRow> rows)
    {
        if (rows.Count is < 1 or > 600) return "Lịch trả nợ có từ 1 đến 600 kỳ.";
        for (var i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            if (r.Principal < 0 || r.Interest < 0) return $"Kỳ {i + 1}: số tiền không được âm.";
            if (r.Principal + r.Interest == 0) return $"Kỳ {i + 1}: chưa có số gốc hoặc lãi.";
            if (decimal.Round(r.Principal, 0) != r.Principal || decimal.Round(r.Interest, 0) != r.Interest) return $"Kỳ {i + 1}: số tiền VND không có số lẻ.";
            if (i > 0 && r.DueDate.Date <= rows[i - 1].DueDate.Date) return $"Kỳ {i + 1}: ngày trả phải sau kỳ trước ({rows[i - 1].DueDate:dd'/'MM'/'yyyy}).";
        }
        return null;
    }

    /// <summary>Kỳ đã đến hạn mà gốc trả luỹ kế thực tế chưa đủ gốc theo lịch luỹ kế → số gốc quá hạn.</summary>
    public static decimal OverduePrincipal(IReadOnlyList<Installment> plan, decimal repaid, DateTime asOf)
        => Math.Max(0, plan.Where(i => i.DueDate.Date < asOf.Date).Sum(i => i.Principal) - repaid);
}
