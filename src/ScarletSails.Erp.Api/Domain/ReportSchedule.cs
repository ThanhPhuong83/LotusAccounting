using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Lịch gửi một báo cáo phân tích qua email (202). Giờ theo giờ Việt Nam. Weekday: 1 = thứ Hai … 7 = Chủ nhật.</summary>
public sealed record ReportScheduleSpec(string Frequency, int? Weekday, int? MonthDay, int Hour, string Period, string Format, string Name, string[] Recipients);

/// <summary>Quy tắc thuần của báo cáo hẹn giờ (unit test): kỳ báo cáo tương đối, lần chạy kế tiếp, kiểm dữ liệu.</summary>
public static class ReportScheduleRules
{
    public const int MaxRecipients = 20;

    /// <summary>Kỳ báo cáo tính lúc gửi (theo ngày gửi, giờ Việt Nam).</summary>
    public static readonly (string Code, string Label)[] Periods =
    [
        ("prev_day", "Hôm qua"), ("prev_week", "Tuần trước (thứ Hai – Chủ nhật)"), ("this_month", "Từ đầu tháng đến hôm qua"), ("prev_month", "Tháng trước"),
        ("this_quarter", "Từ đầu quý đến hôm qua"), ("prev_quarter", "Quý trước"), ("this_year", "Từ đầu năm đến hôm qua"), ("prev_year", "Năm trước"),
    ];

    public static readonly (string Code, string Label)[] Frequencies = [("daily", "Hằng ngày"), ("weekly", "Hằng tuần"), ("monthly", "Hằng tháng")];

    public static string PeriodLabel(string code) => Periods.FirstOrDefault(p => p.Code == code).Label ?? code;

    /// <summary>
    /// Từ ngày – đến ngày của kỳ theo ngày gửi. "Từ đầu … đến hôm qua": gửi đúng ngày đầu tháng / quý / năm thì lấy cả kỳ trước (chưa có ngày nào của kỳ mới).
    /// </summary>
    public static (DateTime From, DateTime To) Range(string period, DateTime runDate)
    {
        var d = runDate.Date;
        var y = d.AddDays(-1);
        static DateTime Q(DateTime x) => new(x.Year, (x.Month - 1) / 3 * 3 + 1, 1);
        return period switch
        {
            "prev_day" => (y, y),
            "prev_week" => WeekOf(d.AddDays(-7)),
            "this_month" => (new DateTime(y.Year, y.Month, 1), y),
            "prev_month" => (new DateTime(d.Year, d.Month, 1).AddMonths(-1), new DateTime(d.Year, d.Month, 1).AddDays(-1)),
            "this_quarter" => (Q(y), y),
            "prev_quarter" => (Q(d).AddMonths(-3), Q(d).AddDays(-1)),
            "this_year" => (new DateTime(y.Year, 1, 1), y),
            "prev_year" => (new DateTime(d.Year - 1, 1, 1), new DateTime(d.Year - 1, 12, 31)),
            _ => throw new ErpException("Kỳ báo cáo không hợp lệ."),
        };
        static (DateTime, DateTime) WeekOf(DateTime x)
        {
            var monday = x.AddDays(-(((int)x.DayOfWeek + 6) % 7));
            return (monday, monday.AddDays(6));
        }
    }

    /// <summary>Lần gửi kế tiếp (giờ Việt Nam) sau thời điểm <paramref name="afterVn"/> (không tính đúng thời điểm đó).</summary>
    public static DateTime NextRun(ReportScheduleSpec s, DateTime afterVn)
    {
        var day = afterVn.Date;
        for (var i = 0; i < 400; i++, day = day.AddDays(1))
        {
            var at = day.AddHours(s.Hour);
            if (at <= afterVn) continue;
            var ok = s.Frequency switch
            {
                "daily" => true,
                "weekly" => ((int)day.DayOfWeek + 6) % 7 + 1 == s.Weekday,
                "monthly" => day.Day == s.MonthDay,
                _ => false,
            };
            if (ok) return at;
        }
        throw new ErpException("Không tính được lần gửi kế tiếp.");
    }

    /// <summary>Kiểm và chuẩn hoá lịch (ngày trong tuần chỉ cho hằng tuần, ngày trong tháng 1–28 chỉ cho hằng tháng).</summary>
    public static ReportScheduleSpec Validate(ReportScheduleSpec s)
    {
        var name = (s.Name ?? "").Trim();
        if (name.Length == 0) throw new ErpException("Nhập tên lịch gửi.");
        if (name.Length > 150) throw new ErpException("Tên lịch gửi tối đa 150 ký tự.");
        if (Frequencies.All(f => f.Code != s.Frequency)) throw new ErpException("Tần suất chỉ là hằng ngày, hằng tuần hoặc hằng tháng.");
        if (s.Hour is < 0 or > 23) throw new ErpException("Giờ gửi từ 0 đến 23.");
        int? weekday = null, monthDay = null;
        if (s.Frequency == "weekly")
            weekday = s.Weekday is >= 1 and <= 7 ? s.Weekday : throw new ErpException("Chọn ngày trong tuần (thứ Hai – Chủ nhật).");
        if (s.Frequency == "monthly")
            monthDay = s.MonthDay is >= 1 and <= 28 ? s.MonthDay : throw new ErpException("Ngày trong tháng từ 1 đến 28 (tháng nào cũng có).");
        if (Periods.All(p => p.Code != s.Period)) throw new ErpException("Kỳ báo cáo không hợp lệ.");
        if (s.Format is not ("xlsx" or "pdf")) throw new ErpException("Tệp gửi kèm chỉ là Excel (xlsx) hoặc PDF.");
        var to = (s.Recipients ?? []).Select(x => (x ?? "").Trim()).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (to.Length == 0) throw new ErpException("Nhập ít nhất một địa chỉ email nhận.");
        if (to.Length > MaxRecipients) throw new ErpException($"Tối đa {MaxRecipients} người nhận.");
        var bad = to.FirstOrDefault(x => !RecurringMail.IsEmail(x) || x.Length > 200);
        if (bad is not null) throw new ErpException($"Email không hợp lệ: {bad}");
        return s with { Name = name, Weekday = weekday, MonthDay = monthDay, Recipients = to };
    }
}
