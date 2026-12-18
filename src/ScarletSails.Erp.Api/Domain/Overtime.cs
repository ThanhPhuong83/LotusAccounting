using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Một lần làm thêm giờ ngoài ca của trung tâm: ngày (ngày bắt đầu), giờ bắt đầu / kết thúc (kết thúc ≤ bắt đầu: qua nửa đêm), số phút nghỉ,
/// số máy chạy trong khung (298; null = mọi máy của trung tâm).</summary>
public sealed record OvertimeRow(int Id, int Center, DateTime Day, TimeSpan Start, TimeSpan End, int BreakMinutes, string? Note = null, int? Units = null)
{
    public Span Window => new(Day.Date + Start, Day.Date + End + (End <= Start ? TimeSpan.FromDays(1) : TimeSpan.Zero));
    /// <summary>Giờ làm (đã trừ nghỉ).</summary>
    public decimal Hours => decimal.Round((decimal)Math.Max(0, Window.Minutes - BreakMinutes) / 60m, 2);
}

/// <summary>
/// Làm thêm giờ ngoài ca (292). Khung làm thêm là một "ca" riêng của ngày: cộng vào năng lực ngày của trung tâm (cả ngày nghỉ), xếp giờ, ca dùng được, OEE tính là
/// thời gian có kế hoạch (ISO 22400-2: thời gian sản xuất có kế hoạch gồm làm thêm đã lên kế hoạch).
/// Giới hạn làm thêm theo người lao động (Điều 107 BLLĐ 2019, Điều 60, 61 NĐ 145/2020/NĐ-CP): ngày thường không quá 50% giờ làm việc bình thường của ngày;
/// ngày nghỉ hằng tuần, lễ, tết không quá 12 giờ; tháng không quá 40 giờ; năm không quá 200 giờ (300 giờ với ngành, nghề, công việc được phép). Phần mềm kiểm
/// theo trung tâm (coi như cùng tổ làm) và chỉ cảnh báo — phân người, sự đồng ý của người lao động, tiền lương làm thêm do quản lý nhân sự.
/// </summary>
public static class Overtime
{
    /// <summary>Mã "ca" của khung làm thêm trên bảng giờ, ca / OEE / trạm (mã ca thường không được trùng).</summary>
    public const string Code = "Làm thêm";
    public const decimal MonthLimit = 40;
    public const decimal RestDayLimit = 12;

    /// <summary>Giờ làm thêm từng ngày (một máy, đã trừ nghỉ).</summary>
    public static Dictionary<DateTime, decimal> ByDay(IEnumerable<OvertimeRow> rows)
        => rows.GroupBy(r => r.Day.Date).ToDictionary(g => g.Key, g => g.Sum(r => r.Hours));

    /// <summary>Giờ máy làm thêm từng ngày của trung tâm có <paramref name="units"/> máy: giờ làm thêm × số máy của lần làm thêm (trống = mọi máy, không quá số máy).</summary>
    public static Dictionary<DateTime, decimal> MachineHoursByDay(IEnumerable<OvertimeRow> rows, int units)
        => UnitsByDay(rows, units).ToDictionary(kv => kv.Key, kv => kv.Value.Sum(x => x.Hours * x.Units));

    /// <summary>Các lần làm thêm từng ngày dạng (giờ, số máy làm thêm) cho lịch năng lực (298).</summary>
    public static Dictionary<DateTime, IReadOnlyList<(decimal Hours, int Units)>> UnitsByDay(IEnumerable<OvertimeRow> rows, int units)
        => rows.GroupBy(r => r.Day.Date).ToDictionary(g => g.Key, g => (IReadOnlyList<(decimal Hours, int Units)>)[.. g.Select(r => (r.Hours, Math.Min(r.Units ?? units, Math.Max(1, units))))]);

    /// <summary>Khung làm thêm của các ngày trong khoảng, dạng ca của ngày (kèm số máy chạy trong khung).</summary>
    public static IEnumerable<(DateTime Day, string Code, OeeShift Shift)> Windows(IEnumerable<OvertimeRow> rows, DateTime from, DateTime to)
        => rows.Where(r => r.Day.Date >= from.Date && r.Day.Date <= to.Date).OrderBy(r => r.Window.Start).Select(r => (r.Day.Date, Code, new OeeShift(r.Window, r.BreakMinutes, null, r.Units)));

    /// <summary>Kiểm một khung làm thêm: độ dài, nghỉ, không trùng ca của trung tâm hay khung làm thêm khác (<paramref name="busy"/>: các khung đã có, kể cả ca qua nửa đêm của ngày trước).</summary>
    public static void Validate(OvertimeRow r, IEnumerable<(string What, Span Span)> busy)
    {
        var w = r.Window;
        if (r.Start == r.End) throw new ErpException($"Ngày {r.Day:dd'/'MM'/'yyyy}: giờ bắt đầu và kết thúc làm thêm phải khác nhau.");
        if (r.BreakMinutes < 0 || r.BreakMinutes >= w.Minutes) throw new ErpException($"Ngày {r.Day:dd'/'MM'/'yyyy}: thời gian nghỉ phải nhỏ hơn thời gian làm thêm.");
        var hit = busy.FirstOrDefault(b => b.Span.Overlap(w) > 0);
        if (hit.What is not null)
            throw new ErpException($"Ngày {r.Day:dd'/'MM'/'yyyy} {Fmt(r.Start)}–{Fmt(r.End)} trùng {hit.What} ({hit.Span.Start:dd'/'MM HH:mm}–{hit.Span.End:dd'/'MM HH:mm}).");
    }

    public static string Fmt(TimeSpan t) => $"{(int)t.TotalHours:00}:{t.Minutes:00}";

    /// <summary>
    /// Cảnh báo giới hạn làm thêm của một trung tâm cho các ngày / tháng / năm chạm khoảng [from, to]. <paramref name="rows"/>: mọi lần làm thêm của trung tâm trong
    /// các năm đó. <paramref name="normalDayHours"/>: giờ làm việc bình thường một ngày của người lao động (ca dài nhất của trung tâm, đã trừ nghỉ).
    /// <paramref name="isWorkDay"/>: ngày làm việc bình thường theo lịch trung tâm (không phải ngày nghỉ hằng tuần, lễ).
    /// </summary>
    public static List<string> Warnings(string center, IReadOnlyCollection<OvertimeRow> rows, decimal normalDayHours, Func<DateTime, bool> isWorkDay, int yearLimit, DateTime from, DateTime to)
    {
        var w = new List<string>();
        foreach (var (day, h) in ByDay(rows).Where(x => x.Key >= from.Date && x.Key <= to.Date).OrderBy(x => x.Key))
        {
            if (isWorkDay(day))
            {
                var lim = decimal.Round(normalDayHours / 2, 2);
                if (h > lim) w.Add($"{center} ngày {day:dd'/'MM'/'yyyy}: làm thêm {h:0.##} giờ, quá 50% giờ làm việc bình thường của ngày ({lim:0.##} giờ).");
            }
            else if (h > RestDayLimit) w.Add($"{center} ngày {day:dd'/'MM'/'yyyy} (ngày nghỉ): làm thêm {h:0.##} giờ, quá {RestDayLimit:0} giờ một ngày.");
        }
        foreach (var g in rows.GroupBy(r => new DateTime(r.Day.Year, r.Day.Month, 1)).OrderBy(g => g.Key))
        {
            if (g.Key > to.Date || g.Key.AddMonths(1) <= from.Date) continue;
            var h = g.Sum(r => r.Hours);
            if (h > MonthLimit) w.Add($"{center} tháng {g.Key:MM'/'yyyy}: làm thêm {h:0.##} giờ, quá {MonthLimit:0} giờ một tháng.");
        }
        foreach (var g in rows.GroupBy(r => r.Day.Year).OrderBy(g => g.Key))
        {
            if (g.Key < from.Year || g.Key > to.Year) continue;
            var h = g.Sum(r => r.Hours);
            if (h > yearLimit) w.Add($"{center} năm {g.Key}: làm thêm {h:0.##} giờ, quá {yearLimit} giờ một năm.");
        }
        return w;
    }
}
