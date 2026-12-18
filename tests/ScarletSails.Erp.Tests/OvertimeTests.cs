using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;
using Xunit;

namespace ScarletSails.Erp.Tests;

/// <summary>Làm thêm giờ ngoài ca (292).</summary>
public class OvertimeTests
{
    private static readonly DateTime Mon = new(2027, 3, 1);                       // thứ hai
    private static OvertimeRow Ot(int day, double from, double to, int brk = 0, int center = 1, int id = 0)
        => new(id, center, Mon.AddDays(day), TimeSpan.FromHours(from), TimeSpan.FromHours(to), brk);

    [Fact]
    public void Window_and_hours_cross_midnight()
    {
        var r = Ot(0, 22, 2, 30);
        Assert.Equal(new Span(Mon.AddHours(22), Mon.AddDays(1).AddHours(2)), r.Window);
        Assert.Equal(3.5m, r.Hours);
        Assert.Equal(2m, Ot(0, 17, 19).Hours);
    }

    [Fact]
    public void Validate_rejects_overlap_with_shift_or_other_overtime()
    {
        var shift = ("ca C1", new Span(Mon.AddHours(8), Mon.AddHours(17)));
        Overtime.Validate(Ot(0, 17, 19), [shift]);                                   // sát cuối ca: được
        var e = Assert.Throws<ErpException>(() => Overtime.Validate(Ot(0, 16, 19), [shift]));
        Assert.Contains("trùng ca C1", e.Message);
        // Ca đêm hôm trước 22:00–06:00 chồng khung 05:00–07:00 của hôm nay.
        Assert.Throws<ErpException>(() => Overtime.Validate(Ot(1, 5, 7), [("ca C3", new Span(Mon.AddHours(22), Mon.AddDays(1).AddHours(6)))]));
        Assert.Throws<ErpException>(() => Overtime.Validate(Ot(0, 18, 20), [("lần làm thêm khác", Ot(0, 17, 19).Window)]));
        Assert.Throws<ErpException>(() => Overtime.Validate(Ot(0, 17, 18, 60), []));  // nghỉ bằng cả khung
    }

    [Fact]
    public void Warnings_day_rest_day_month_year()
    {
        bool Work(DateTime d) => d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday);
        // Ngày thường ca 8 giờ: tối đa 4 giờ; thứ bảy (nghỉ) 13 giờ > 12.
        var rows = new List<OvertimeRow> { Ot(0, 17, 21), Ot(1, 17, 22), Ot(5, 7, 20) };
        var w = Overtime.Warnings("TT1", rows, 8, Work, 200, Mon, Mon.AddDays(6));
        Assert.Equal(2, w.Count);
        Assert.Contains(w, x => x.Contains("02/03/2027") && x.Contains("5 giờ") && x.Contains("(4 giờ)"));
        Assert.Contains(w, x => x.Contains("06/03/2027 (ngày nghỉ)") && x.Contains("13 giờ"));
        // Tháng: 11 ngày × 4 giờ = 44 > 40.
        var month = Enumerable.Range(0, 11).Select(k => Ot(k, 17, 21)).ToList();
        Assert.Contains(Overtime.Warnings("TT1", month, 8, _ => true, 200, Mon, Mon), x => x.Contains("tháng 03/2027") && x.Contains("44 giờ"));
        // Năm: 220 giờ — cảnh báo khi giới hạn 200, không khi 300; ngày ngoài khoảng xem không báo theo ngày.
        var year = Enumerable.Range(0, 55).Select(k => Ot(k * 5, 17, 21)).ToList();
        Assert.Contains(Overtime.Warnings("TT1", year, 8, _ => true, 200, Mon, Mon), x => x.Contains("năm 2027") && x.Contains("220 giờ"));
        Assert.DoesNotContain(Overtime.Warnings("TT1", year, 8, _ => true, 300, Mon, Mon), x => x.Contains("năm"));
    }

    [Fact]
    public void Calendar_adds_overtime_even_on_rest_day_but_not_to_normal_capacity()
    {
        var sat = Mon.AddDays(5);
        var cal = new WorkCalendar(new WorkCenterSpec(1, "TT1", 2, 8, 1, 90, "1111100", 0), [], null, null,
            Overtime.ByDay([Ot(0, 17, 19), Ot(5, 7, 12, 30)]));
        Assert.Equal(14.4m + 3.6m, cal.Capacity(Mon));                               // 2 máy × 8 × 90% + 2 máy × 2 giờ × 90%
        Assert.Equal(14.4m, cal.NormalCapacity(Mon));
        Assert.Equal(14.4m, cal.PlannedCapacity(Mon));                               // công suất bình thường không gồm làm thêm
        Assert.Equal(8.1m, cal.Capacity(sat));                                        // thứ bảy: 4,5 giờ × 2 × 90%
        Assert.Equal(0, cal.PlannedCapacity(sat));
        Assert.Equal(4.5m, cal.OvertimeHours(sat));
    }

    [Fact]
    public void Shift_plan_uses_overtime_window_after_the_shift()
    {
        // Ca 08–12, làm thêm 17–19: 5 giờ máy → 08–12 rồi 17–18.
        IReadOnlyList<ShiftWindow> W(int _, DateTime d) => d == Mon
            ? [new ShiftWindow("C1", new Span(Mon.AddHours(8), Mon.AddHours(12)), 0), new ShiftWindow(Overtime.Code, Ot(0, 17, 19).Window, 0)]
            : [];
        var r = ShiftPlan.Run([new ShiftOp(1, 0, 10, null, 7, 1, new Dictionary<DateTime, decimal> { [Mon] = 5 })], W, _ => 1, _ => 100, Mon);
        Assert.Equal((Mon.AddHours(8), Mon.AddHours(18)), (r[0].Start, r[0].End));
        Assert.Equal([("C1", Mon.AddHours(12)), (Overtime.Code, Mon.AddHours(18))], r[0].Slots.Select(s => (s.Shift, s.End)));
        Assert.False(r[0].Spill);
    }
}
