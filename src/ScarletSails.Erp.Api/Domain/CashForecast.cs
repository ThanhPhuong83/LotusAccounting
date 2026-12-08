using System.Globalization;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Một khoản dự kiến thu (+) / chi (−). Kind: ar = hoá đơn phải thu, so = đơn bán chưa lập HĐ, ap = hoá đơn phải trả, po = đơn mua chưa lập HĐ.</summary>
public sealed record CashItem(string Kind, int? PartnerId, string? PartnerCode, string? PartnerName, string Doc, DateTime Date, decimal Amount);

public sealed record CashPeriod(int Index, DateTime From, DateTime To, string Label);

public sealed record CashRow(CashPeriod Period, decimal Opening, decimal ArIn, decimal SoIn, decimal ApOut, decimal PoOut, decimal Closing)
{
    public decimal Net => ArIn + SoIn - ApOut - PoOut;
}

/// <summary>Dự báo dòng tiền: chia kỳ (tuần / tháng từ ngày bắt đầu), xếp khoản vào kỳ theo ngày dự kiến; khoản đã quá ngày vào kỳ đầu.</summary>
public static class CashForecast
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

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
        var sums = periods.Select(_ => new decimal[4]).ToArray();
        foreach (var it in items)
        {
            var p = PeriodOf(periods, it.Date);
            if (p < 0) continue;
            var k = it.Kind switch { "ar" => 0, "so" => 1, "ap" => 2, _ => 3 };
            sums[p][k] += Math.Abs(it.Amount);
        }
        var rows = new List<CashRow>();
        var bal = opening;
        foreach (var per in periods)
        {
            var s = sums[per.Index];
            var close = bal + s[0] + s[1] - s[2] - s[3];
            rows.Add(new(per, bal, s[0], s[1], s[2], s[3], close));
            bal = close;
        }
        return rows;
    }
}
