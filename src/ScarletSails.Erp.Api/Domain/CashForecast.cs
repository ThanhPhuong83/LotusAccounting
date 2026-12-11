using System.Globalization;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>
/// Một khoản dự kiến thu / chi. Kind: ar = hoá đơn phải thu, so = đơn bán chưa lập HĐ, rin = thu định kỳ (thu);
/// ap = hoá đơn phải trả, po = đơn mua chưa lập HĐ, loan = trả nợ vay (gốc + lãi), tax = nộp thuế đã ghi nhận còn nợ, taxe = thuế ước tính
/// (kỳ chưa phát sinh đủ), rout = chi định kỳ, pay = trả lương, nộp bảo hiểm, KPCĐ (chi), lend = thu nợ khế ước cho vay (gốc + lãi, thu — 121).
/// </summary>
public sealed record CashItem(string Kind, int? PartnerId, string? PartnerCode, string? PartnerName, string Doc, DateTime Date, decimal Amount);

/// <summary>Bảng lương một tháng: phải trả (lương thực lĩnh, bảo hiểm cả hai phần, KPCĐ) và đã trả.</summary>
public sealed record PayrollMonth(int Year, int Month, decimal Salary, decimal Insurance, decimal Union, decimal SalaryPaid, decimal InsurancePaid, decimal UnionPaid);

/// <summary>Khoản thu / chi định kỳ nhập tay (lương, thuê nhà, điện nước…): monthly / quarterly / yearly, ngày trong tháng.</summary>
public sealed record CashRecurringRule(string Name, string Direction, decimal Amount, string Frequency, int Day, DateTime Start, DateTime? End);

public sealed record CashPeriod(int Index, DateTime From, DateTime To, string Label);

public sealed record CashRow(CashPeriod Period, decimal Opening, decimal ArIn, decimal SoIn, decimal ApOut, decimal PoOut, decimal Closing,
    decimal LoanOut = 0, decimal TaxOut = 0, decimal RecIn = 0, decimal RecOut = 0, decimal PayOut = 0, decimal TaxEstOut = 0, decimal LendIn = 0)
{
    public decimal Net => ArIn + SoIn + RecIn + LendIn - ApOut - PoOut - LoanOut - TaxOut - RecOut - PayOut - TaxEstOut;
}

/// <summary>Dự báo dòng tiền: chia kỳ (tuần / tháng từ ngày bắt đầu), xếp khoản vào kỳ theo ngày dự kiến; khoản đã quá ngày vào kỳ đầu.</summary>
public static class CashForecast
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>Thứ tự cột cộng dồn trong <see cref="Build"/>.</summary>
    public static readonly string[] Kinds = ["ar", "so", "ap", "po", "loan", "tax", "rin", "rout", "pay", "taxe", "lend"];

    public static bool IsInflow(string kind) => kind is "ar" or "so" or "rin" or "lend";

    /// <summary>Lương tháng M trả ngày payDay của tháng M + 1 (tháng ngắn lấy ngày cuối).</summary>
    public static DateTime SalaryDue(int year, int month, int payDay)
    {
        var m = new DateTime(year, month, 1).AddMonths(1);
        return new DateTime(m.Year, m.Month, Math.Min(payDay, DateTime.DaysInMonth(m.Year, m.Month)));
    }

    /// <summary>Bảo hiểm, KPCĐ tháng M: hạn dự kiến ngày cuối tháng M + 1.</summary>
    public static DateTime InsuranceDue(int year, int month) => new DateTime(year, month, 1).AddMonths(2).AddDays(-1);

    /// <summary>
    /// Khoản chi lương / bảo hiểm cho dự báo: phần còn phải trả của các bảng lương đã nhận (khoản quá hạn chỉ khi includeOverdue) +
    /// ước tính các tháng sau bảng lương gần nhất (bằng tháng đó) có hạn trong [asOf, horizon]. Bảng lương gần nhất cũ quá 3 tháng thì không ước tính.
    /// Thuế TNCN không tính ở đây (thuế còn nợ + thuế ước tính các kỳ sau).
    /// </summary>
    public static List<CashItem> PayrollItems(IReadOnlyList<PayrollMonth> months, DateTime asOf, DateTime horizon, int payDay, bool includeOverdue)
    {
        var items = new List<CashItem>();
        void Add(DateTime due, decimal amount, string doc)
        {
            if (amount <= 0 || due.Date > horizon.Date || (!includeOverdue && due.Date < asOf.Date)) return;
            items.Add(new("pay", null, null, null, doc, due, amount));
        }
        foreach (var m in months)
        {
            Add(SalaryDue(m.Year, m.Month, payDay), m.Salary - m.SalaryPaid, $"Lương tháng {m.Month:00}/{m.Year} (còn phải trả)");
            Add(InsuranceDue(m.Year, m.Month), m.Insurance + m.Union - m.InsurancePaid - m.UnionPaid, $"BHXH, BHYT, BHTN, KPCĐ tháng {m.Month:00}/{m.Year} (còn phải nộp)");
        }
        var last = months.OrderBy(m => m.Year).ThenBy(m => m.Month).LastOrDefault();
        if (last is null || new DateTime(last.Year, last.Month, 1) < new DateTime(asOf.Year, asOf.Month, 1).AddMonths(-3)) return items;
        for (var k = 1; k <= 60; k++)
        {
            var d = new DateTime(last.Year, last.Month, 1).AddMonths(k);
            var sal = SalaryDue(d.Year, d.Month, payDay);
            var ins = InsuranceDue(d.Year, d.Month);
            if (sal.Date > horizon.Date && ins.Date > horizon.Date) break;
            var basis = $"ước tính theo bảng lương {last.Month:00}/{last.Year}";
            if (sal.Date >= asOf.Date) Add(sal, last.Salary, $"Lương tháng {d.Month:00}/{d.Year} ({basis})");
            if (ins.Date >= asOf.Date) Add(ins, last.Insurance + last.Union, $"BHXH, BHYT, BHTN, KPCĐ tháng {d.Month:00}/{d.Year} ({basis})");
        }
        return items;
    }

    /// <summary>
    /// Ngày phát sinh của khoản định kỳ trong [from, to]: mỗi 1 / 3 / 12 tháng kể từ tháng bắt đầu, đúng ngày trong tháng (tháng ngắn lấy ngày cuối);
    /// không trước ngày bắt đầu, không sau ngày kết thúc.
    /// </summary>
    public static IEnumerable<DateTime> Occurrences(CashRecurringRule r, DateTime from, DateTime to)
    {
        var step = r.Frequency switch { "quarterly" => 3, "yearly" => 12, _ => 1 };
        var m = new DateTime(r.Start.Year, r.Start.Month, 1);
        for (var guard = 0; guard < 2400 && m <= to.Date; guard++, m = m.AddMonths(step))
        {
            var d = new DateTime(m.Year, m.Month, Math.Min(r.Day, DateTime.DaysInMonth(m.Year, m.Month)));
            if (d < r.Start.Date || d < from.Date || d > to.Date || (r.End is DateTime e && d > e.Date)) continue;
            yield return d;
        }
    }

    /// <summary>Tuần: 7 ngày liên tiếp từ <paramref name="start"/>. Tháng: kỳ đầu từ start đến cuối tháng, sau đó tháng dương lịch.</summary>
    public static List<CashPeriod> Periods(DateTime start, string unit, int count)
    {
        start = start.Date;
        var list = new List<CashPeriod>();
        var from = start;
        for (var i = 0; i < count; i++)
        {
            DateTime to;
            string label;
            if (unit == "month")
            {
                to = new DateTime(from.Year, from.Month, 1).AddMonths(1).AddDays(-1);
                label = $"T{from.Month:00}/{from.Year}";
            }
            else
            {
                to = from.AddDays(6);
                label = $"{from.ToString("dd'/'MM", Inv)}–{to.ToString("dd'/'MM", Inv)}";
            }
            list.Add(new(i, from, to, label));
            from = to.AddDays(1);
        }
        return list;
    }

    /// <summary>Kỳ của một ngày: trước kỳ đầu → kỳ đầu; sau kỳ cuối → -1 (ngoài khoảng dự báo).</summary>
    public static int PeriodOf(IReadOnlyList<CashPeriod> periods, DateTime date)
    {
        if (periods.Count == 0) return -1;
        if (date.Date <= periods[0].To) return 0;
        for (var i = 1; i < periods.Count; i++)
            if (date.Date <= periods[i].To) return i;
        return -1;
    }

    public static List<CashRow> Build(IReadOnlyList<CashPeriod> periods, decimal opening, IEnumerable<CashItem> items)
    {
        var sums = periods.Select(_ => new decimal[Kinds.Length]).ToArray();
        foreach (var it in items)
        {
            var p = PeriodOf(periods, it.Date);
            if (p < 0) continue;
            var k = Array.IndexOf(Kinds, it.Kind);
            if (k < 0) throw new ArgumentException($"Loại khoản dự báo không hợp lệ: {it.Kind}");
            sums[p][k] += Math.Abs(it.Amount);
        }
        var rows = new List<CashRow>();
        var bal = opening;
        foreach (var per in periods)
        {
            var s = sums[per.Index];
            var close = bal + s[0] + s[1] + s[6] + s[10] - s[2] - s[3] - s[4] - s[5] - s[7] - s[8] - s[9];
            rows.Add(new(per, bal, s[0], s[1], s[2], s[3], close, s[4], s[5], s[6], s[7], s[8], s[9], s[10]));
            bal = close;
        }
        return rows;
    }
}
