using System.Globalization;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Lịch lập chứng từ định kỳ: ngày đến hạn của từng kỳ, khoá kỳ, điền diễn giải theo kỳ.</summary>
public static class RecurringVoucher
{
    public sealed record Rule(string Frequency, int Day, DateTime Start, DateTime? End);
    public sealed record Occurrence(string Period, DateTime Date);

    public static int Step(string frequency) => frequency switch { "quarterly" => 3, "yearly" => 12, _ => 1 };

    /// <summary>Ngày của kỳ trong tháng: ngày cố định (tháng ngắn lấy ngày cuối) hoặc 0 = ngày cuối tháng.</summary>
    public static DateTime DayIn(int year, int month, int day)
    {
        var last = DateTime.DaysInMonth(year, month);
        return new DateTime(year, month, day <= 0 ? last : Math.Min(day, last));
    }

    /// <summary>Các kỳ có ngày lập trong khoảng [start, until] (và không quá ngày kết thúc): mỗi 1 / 3 / 12 tháng từ tháng bắt đầu.</summary>
    public static List<Occurrence> Occurrences(Rule r, DateTime until)
    {
        var list = new List<Occurrence>();
        var step = Step(r.Frequency);
        var m = new DateTime(r.Start.Year, r.Start.Month, 1);
        for (var guard = 0; guard < 1200 && m <= until.Date; guard++, m = m.AddMonths(step))
        {
            var d = DayIn(m.Year, m.Month, r.Day);
            if (d < r.Start.Date) continue;
            if (d > until.Date || (r.End is DateTime e && d > e.Date)) break;
            list.Add(new Occurrence(PeriodKey(d, r.Frequency), d));
        }
        return list;
    }

    /// <summary>Kỳ kế tiếp sau <paramref name="after"/> (null nếu đã hết hạn mẫu).</summary>
    public static Occurrence? Next(Rule r, DateTime after)
    {
        var step = Step(r.Frequency);
        var m = new DateTime(r.Start.Year, r.Start.Month, 1);
        for (var guard = 0; guard < 1200; guard++, m = m.AddMonths(step))
        {
            var d = DayIn(m.Year, m.Month, r.Day);
            if (r.End is DateTime e && d > e.Date) return null;
            if (d >= r.Start.Date && d > after.Date) return new Occurrence(PeriodKey(d, r.Frequency), d);
        }
        return null;
    }

    /// <summary>Khoá kỳ: 2026-03 (tháng), 2026-Q1 (quý), 2026 (năm).</summary>
    public static string PeriodKey(DateTime d, string frequency) => frequency switch
    {
        "quarterly" => $"{d.Year}-Q{(d.Month - 1) / 3 + 1}",
        "yearly" => d.Year.ToString(CultureInfo.InvariantCulture),
        _ => d.ToString("yyyy-MM", CultureInfo.InvariantCulture),
    };

    /// <summary>Tên kỳ để hiện: "tháng 03/2026", "quý 1/2026", "năm 2026".</summary>
    public static string PeriodLabel(DateTime d, string frequency) => frequency switch
    {
        "quarterly" => $"quý {(d.Month - 1) / 3 + 1}/{d.Year}",
        "yearly" => $"năm {d.Year}",
        _ => $"tháng {d:MM}/{d.Year}",
    };

    /// <summary>Điền chỗ trống trong diễn giải: {ky} → "tháng 03/2026"…, {thang} → 03/2026, {nam} → 2026, {quy} → 1/2026.</summary>
    public static string? Fill(string? text, DateTime d, string frequency)
    {
        if (string.IsNullOrEmpty(text)) return text;
        return text.Replace("{ky}", PeriodLabel(d, frequency), StringComparison.OrdinalIgnoreCase)
            .Replace("{thang}", d.ToString("MM'/'yyyy", CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase)
            .Replace("{quy}", $"{(d.Month - 1) / 3 + 1}/{d.Year}", StringComparison.OrdinalIgnoreCase)
            .Replace("{nam}", d.Year.ToString(CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase);
    }
}
