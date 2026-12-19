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

    // ------------------------------------------------------------ đợt 2 (311)

    [Fact]
    public void Route_user_on_a_day_follows_assignment_history()
    {
        var h = new List<(DateTime, int?)> { (new DateTime(2026, 12, 1), 10), (new DateTime(2026, 12, 10), 20), (new DateTime(2026, 12, 15), null) };
        Assert.Null(DmsRules.RouteUserOn(h, 99, new DateTime(2026, 11, 30)));   // tuyến chưa lập
        Assert.Equal(10, DmsRules.RouteUserOn(h, 99, new DateTime(2026, 12, 1)));
        Assert.Equal(10, DmsRules.RouteUserOn(h, 99, new DateTime(2026, 12, 9)));
        Assert.Equal(20, DmsRules.RouteUserOn(h, 99, new DateTime(2026, 12, 10)));
        Assert.Null(DmsRules.RouteUserOn(h, 99, new DateTime(2026, 12, 20)));   // bỏ giao người
        Assert.Equal(99, DmsRules.RouteUserOn([], 99, new DateTime(2026, 12, 20)));
    }

    [Fact]
    public void Planned_days_list_every_scheduled_day_in_range()
    {
        // Thứ Sáu tháng 12/2026: 4, 11, 18, 25; tuần 2 của tháng = 11/12.
        Assert.Equal([new DateTime(2026, 12, 4), new DateTime(2026, 12, 11), new DateTime(2026, 12, 18), new DateTime(2026, 12, 25)],
            DmsRules.PlannedDays(new DateTime(2026, 12, 1), new DateTime(2026, 12, 31), 5, "w").ToList());
        Assert.Equal([new DateTime(2026, 12, 11)], DmsRules.PlannedDays(new DateTime(2026, 12, 1), new DateTime(2026, 12, 31), 5, "m2").ToList());
        Assert.Empty(DmsRules.PlannedDays(new DateTime(2026, 12, 19), new DateTime(2026, 12, 24), 5, "w"));
    }

    [Fact]
    public void Survey_options_are_trimmed_deduplicated_and_bounded()
    {
        Assert.Equal(["Có", "Không"], DmsRules.SurveyOptions(" Có \n\nKhông\ncó\n", "Câu 1"));
        Assert.Throws<ErpException>(() => DmsRules.SurveyOptions("Một", "Câu 1"));
        Assert.Throws<ErpException>(() => DmsRules.SurveyOptions(string.Join("\n", Enumerable.Range(1, 31)), "Câu 1"));
        Assert.Throws<ErpException>(() => DmsRules.SurveyOptions("A\n" + new string('x', 101), "Câu 1"));
    }

    [Fact]
    public void Survey_answers_are_checked_by_question_kind()
    {
        const string opts = "Có\nKhông\nKhông rõ";
        Assert.Equal("Không", DmsRules.CheckAnswer("choice", opts, true, "C1", null, null, ["không"])!.Text);
        Assert.Throws<ErpException>(() => DmsRules.CheckAnswer("choice", opts, true, "C1", null, null, ["Có", "Không"]));
        Assert.Throws<ErpException>(() => DmsRules.CheckAnswer("choice", opts, true, "C1", null, null, ["Khác"]));
        Assert.Throws<ErpException>(() => DmsRules.CheckAnswer("choice", opts, true, "C1", null, null, []));
        Assert.Null(DmsRules.CheckAnswer("choice", opts, false, "C1", null, null, null));
        // Chọn nhiều ghi theo thứ tự khai báo.
        Assert.Equal("Có; Không rõ", DmsRules.CheckAnswer("multi", opts, false, "C2", null, null, ["Không rõ", "Có"])!.Text);
        Assert.Equal(12000m, DmsRules.CheckAnswer("price", null, true, "C3", null, 12000m, null)!.Number);
        Assert.Throws<ErpException>(() => DmsRules.CheckAnswer("price", null, true, "C3", null, 12000.5m, null));
        Assert.Throws<ErpException>(() => DmsRules.CheckAnswer("number", null, true, "C4", null, -1m, null));
        Assert.Throws<ErpException>(() => DmsRules.CheckAnswer("number", null, true, "C4", null, null, null));
        Assert.Equal(1.5m, DmsRules.CheckAnswer("number", null, false, "C4", null, 1.5m, null)!.Number);
        Assert.Equal("Đối thủ giảm 10%", DmsRules.CheckAnswer("text", null, true, "C5", "  Đối thủ giảm 10% ", null, null)!.Text);
        Assert.Throws<ErpException>(() => DmsRules.CheckAnswer("text", null, true, "C5", "  ", null, null));
        Assert.Throws<ErpException>(() => DmsRules.CheckAnswer("text", null, false, "C5", new string('x', 1001), null, null));
    }

    [Fact]
    public void Survey_applies_by_outlet_type_and_area_subtree()
    {
        int[] north = [1, 2, 3];
        Assert.True(DmsRules.SurveyApplies(null, null, 5, 9));
        Assert.True(DmsRules.SurveyApplies(5, north, 5, 2));
        Assert.False(DmsRules.SurveyApplies(5, north, 6, 2));
        Assert.False(DmsRules.SurveyApplies(null, north, 5, 9));
        Assert.False(DmsRules.SurveyApplies(null, north, 5, null));
    }

    [Fact]
    public void Average_time_of_day_is_rounded_to_minutes()
    {
        Assert.Equal("07:45", DmsRules.AvgTime([new TimeSpan(7, 30, 0), new TimeSpan(8, 0, 0)]));
        Assert.Equal("17:05", DmsRules.AvgTime([new TimeSpan(17, 5, 20)]));
        Assert.Null(DmsRules.AvgTime([]));
    }

    [Fact]
    public void Spread_splits_whole_amount_by_weight()
    {
        Assert.Equal([33_334m, 33_333m, 33_333m], DmsRules.Spread(100_000, [1m, 1m, 1m]));
        Assert.Equal([75_000m, 25_000m], DmsRules.Spread(100_000, [300m, 100m]));
        Assert.Equal([0m, 7m], DmsRules.Spread(7, [0m, 5m]));
        var parts = DmsRules.Spread(1_000_001, [123m, 456m, 789m]);
        Assert.Equal(1_000_001m, parts.Sum());
        Assert.All(parts, p => Assert.Equal(decimal.Round(p, 0), p));
        Assert.Throws<ArgumentException>(() => DmsRules.Spread(10.5m, [1m]));
        Assert.Throws<ArgumentException>(() => DmsRules.Spread(10, [0m]));
    }

    [Fact]
    public void Display_month_outcome_and_overlap()
    {
        Assert.Equal("pass", DmsRules.DisplayOutcome(2, 0, 2));
        Assert.Equal("pass", DmsRules.DisplayOutcome(2, 3, 1));
        Assert.Equal("pending", DmsRules.DisplayOutcome(1, 1, 2));
        Assert.Equal("fail", DmsRules.DisplayOutcome(0, 1, 2));
        var d = new DateTime(2026, 12, 1);
        Assert.True(DmsRules.Overlaps(d, null, d.AddMonths(5), d.AddMonths(6)));
        Assert.True(DmsRules.Overlaps(d, d.AddDays(10), d.AddDays(10), d.AddDays(20)));
        Assert.False(DmsRules.Overlaps(d, d.AddDays(9), d.AddDays(10), d.AddDays(20)));
        Assert.False(DmsRules.Overlaps(d.AddDays(21), null, d.AddDays(10), d.AddDays(20)));
    }

    [Fact]
    public void Van_return_within_counted_and_book_stock()
    {
        Assert.Null(DmsRules.VanReturnProblem("A", 3, 2, 2));
        Assert.Null(DmsRules.VanReturnProblem("A", 3, 3, 0));
        Assert.Null(DmsRules.VanReturnProblem("A", 3, 3, 1.5m));
        Assert.Contains("không âm", DmsRules.VanReturnProblem("A", 3, 3, -1));
        Assert.Contains("không âm", DmsRules.VanReturnProblem("A", 3, 3, 0.0001m));
        Assert.Contains("số đếm", DmsRules.VanReturnProblem("A", 3, 2, 3));
        Assert.Contains("tồn sổ sách", DmsRules.VanReturnProblem("B", 30, 31, 31));
    }

    [Fact]
    public void Npp_prorate_by_delivered_quantity()
    {
        Assert.Equal(12000m, DmsRules.Prorate(12000, 12, 12));
        Assert.Equal(10000m, DmsRules.Prorate(12000, 12, 10));
        Assert.Equal(3333m, DmsRules.Prorate(10000, 3, 1));
        Assert.Equal(0m, DmsRules.Prorate(10000, 3, 0));
        Assert.Throws<ArgumentException>(() => DmsRules.Prorate(100, 2, 3));
        Assert.Throws<ArgumentException>(() => DmsRules.Prorate(100, 0, 0));
    }

    [Fact]
    public void Npp_suggest_order_quantity()
    {
        Assert.Equal(95.572m, DmsRules.NppSuggest(10, 7, 90, 33, 0));
        Assert.Equal(0m, DmsRules.NppSuggest(10, 7, 90, 33, 96));
        Assert.Equal(0m, DmsRules.NppSuggest(0, 30, 7, 0, 0));
        Assert.Equal(14m, DmsRules.NppSuggest(60, 30, 7, 0, 0));
        Assert.Equal(4m, DmsRules.NppSuggest(60, 30, 7, 5, 5));
        Assert.Throws<ArgumentException>(() => DmsRules.NppSuggest(1, 0, 7, 0, 0));
    }

    [Theory]
    [InlineData(10000, 10000, 0, false)]
    [InlineData(10000, 9999.99, 0, true)]
    [InlineData(10000, 9500, 5, false)]
    [InlineData(10000, 9499, 5, true)]
    [InlineData(10000, 10500, 5, false)]
    [InlineData(10000, 10501, 5, true)]
    [InlineData(0, 100, 100, true)]
    public void Price_request_needs_approval_over_tolerance(decimal list, decimal price, decimal tolerance, bool expected)
        => Assert.Equal(expected, DmsRules.PriceNeedsApproval(list, price, tolerance));
}
