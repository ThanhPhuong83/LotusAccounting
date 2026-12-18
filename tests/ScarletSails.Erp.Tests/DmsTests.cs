using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Tests;

public class DmsTests
{
    [Fact]
    public void Weekly_schedule_matches_the_weekday_only()
    {
        // 18/12/2026 là thứ Sáu (ISO 5), Chủ nhật = 7.
        Assert.Equal(5, DmsRules.IsoWeekday(new DateTime(2026, 12, 18)));
        Assert.Equal(7, DmsRules.IsoWeekday(new DateTime(2026, 12, 20)));
        Assert.True(DmsRules.PlannedOn(new DateTime(2026, 12, 18), 5, "w"));
        Assert.False(DmsRules.PlannedOn(new DateTime(2026, 12, 18), 4, "w"));
        Assert.False(DmsRules.PlannedOn(new DateTime(2026, 12, 18), 5, "x"));
    }

    [Fact]
    public void Odd_even_weeks_follow_iso_week_number()
    {
        // 18/12/2026 thuộc tuần ISO 51 (lẻ), 25/12/2026 tuần 52 (chẵn); 1/1/2027 (thứ Sáu) thuộc tuần 53 của 2026 (lẻ).
        Assert.True(DmsRules.PlannedOn(new DateTime(2026, 12, 18), 5, "odd"));
        Assert.False(DmsRules.PlannedOn(new DateTime(2026, 12, 18), 5, "even"));
        Assert.True(DmsRules.PlannedOn(new DateTime(2026, 12, 25), 5, "even"));
        Assert.True(DmsRules.PlannedOn(new DateTime(2027, 1, 1), 5, "odd"));
    }

    [Fact]
    public void Nth_week_of_month_is_the_nth_occurrence_of_the_weekday()
    {
        // Thứ Sáu tháng 1/2027: 1, 8, 15, 22, 29 — lần 5 (29) không thuộc lịch tháng.
        Assert.True(DmsRules.PlannedOn(new DateTime(2027, 1, 1), 5, "m1"));
        Assert.True(DmsRules.PlannedOn(new DateTime(2027, 1, 8), 5, "m2"));
        Assert.True(DmsRules.PlannedOn(new DateTime(2027, 1, 15), 5, "m3"));
        Assert.True(DmsRules.PlannedOn(new DateTime(2027, 1, 22), 5, "m4"));
        Assert.False(DmsRules.PlannedOn(new DateTime(2027, 1, 8), 5, "m1"));
        foreach (var f in new[] { "m1", "m2", "m3", "m4" }) Assert.False(DmsRules.PlannedOn(new DateTime(2027, 1, 29), 5, f));
        Assert.All(DmsRules.Freqs, f => Assert.False(string.IsNullOrEmpty(DmsRules.FreqName(f))));
    }

    [Fact]
    public void Distance_is_great_circle_in_metres()
    {
        Assert.Equal(0, DmsRules.DistanceM(21.0285, 105.8542, 21.0285, 105.8542), 3);
        // 0,0027 độ vĩ ≈ 300 m; 1 độ kinh tại xích đạo ≈ 111,2 km.
        Assert.InRange(DmsRules.DistanceM(21.0285, 105.8542, 21.0312, 105.8542), 299, 302);
        Assert.InRange(DmsRules.DistanceM(0, 0, 0, 1), 111_150, 111_250);
    }

    [Fact]
    public void Checkin_records_first_location_warns_or_blocks_when_far()
    {
        var ok = DmsRules.EvaluateCheckin(21.0285m, 105.8542m, 21.0290m, 105.8542m, 200, true);
        Assert.Equal((56, false, false, (string?)null), (ok.DistanceM!.Value, ok.OffSite, ok.FirstLocation, ok.Error));
        var warn = DmsRules.EvaluateCheckin(21.0285m, 105.8542m, 21.0312m, 105.8542m, 200, false);
        Assert.True(warn.OffSite && warn.Error is null && warn.DistanceM == 300);
        var block = DmsRules.EvaluateCheckin(21.0285m, 105.8542m, 21.0312m, 105.8542m, 200, true);
        Assert.Contains("300 m", block.Error);
        var first = DmsRules.EvaluateCheckin(null, null, 21.03m, 105.85m, 200, true);
        Assert.True(first.FirstLocation && first.DistanceM is null && first.Error is null);
        // Không có vị trí (ngoài giờ làm / điện thoại từ chối): không so, không chặn, không ghi toạ độ điểm.
        var none = DmsRules.EvaluateCheckin(21.0285m, 105.8542m, null, null, 200, true);
        Assert.Equal(new DmsRules.Checkin(null, false, false, null), none);
        Assert.False(DmsRules.EvaluateCheckin(null, null, null, null, 200, true).FirstLocation);
    }

    [Fact]
    public void Device_time_is_accepted_only_within_window()
    {
        var now = new DateTimeOffset(2026, 12, 18, 3, 0, 0, TimeSpan.Zero);
        Assert.Equal(now.AddHours(-47), DmsRules.ActionTime(now.AddHours(-47), now));
        Assert.Equal(now.AddMinutes(4), DmsRules.ActionTime(now.AddMinutes(4), now));
        Assert.Equal(now, DmsRules.ActionTime(now.AddHours(-49), now));
        Assert.Equal(now, DmsRules.ActionTime(now.AddMinutes(10), now));
        Assert.Equal(now, DmsRules.ActionTime(null, now));
    }

    [Fact]
    public void Work_hours_are_half_open_and_coords_validated()
    {
        var from = new TimeSpan(7, 0, 0);
        var to = new TimeSpan(18, 0, 0);
        Assert.True(DmsRules.InWorkHours(new DateTime(2026, 12, 18, 7, 0, 0), from, to));
        Assert.True(DmsRules.InWorkHours(new DateTime(2026, 12, 18, 17, 59, 0), from, to));
        Assert.False(DmsRules.InWorkHours(new DateTime(2026, 12, 18, 18, 0, 0), from, to));
        Assert.False(DmsRules.InWorkHours(new DateTime(2026, 12, 18, 6, 59, 0), from, to));
        Assert.Equal(21.028512m, DmsRules.Coord(21.0285123m, -90, 90, "Vĩ độ"));
        Assert.Null(DmsRules.Coord(null, -90, 90, "Vĩ độ"));
        Assert.Throws<ErpException>(() => DmsRules.Coord(91m, -90, 90, "Vĩ độ"));
    }
}
