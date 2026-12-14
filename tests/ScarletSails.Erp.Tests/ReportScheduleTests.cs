using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Features;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Tests;

public class ReportScheduleTests
{
    private static ReportScheduleSpec S(string freq = "daily", int? wd = null, int? md = null, int hour = 7, string period = "prev_month", string fmt = "xlsx",
        string name = "Doanh số tháng", params string[] to) => new(freq, wd, md, hour, period, fmt, name, to.Length == 0 ? ["a@b.vn"] : to);

    [Theory]
    [InlineData("prev_day", "2026-12-14", "2026-12-13", "2026-12-13")]
    [InlineData("prev_week", "2026-12-14", "2026-12-07", "2026-12-13")]   // 14/12/2026 là thứ Hai
    [InlineData("prev_week", "2026-12-20", "2026-12-07", "2026-12-13")]   // Chủ nhật: tuần trước là tuần 07–13
    [InlineData("this_month", "2026-12-14", "2026-12-01", "2026-12-13")]
    [InlineData("this_month", "2026-12-01", "2026-11-01", "2026-11-30")]  // ngày đầu tháng: cả tháng trước
    [InlineData("prev_month", "2026-03-01", "2026-02-01", "2026-02-28")]
    [InlineData("this_quarter", "2026-12-14", "2026-10-01", "2026-12-13")]
    [InlineData("prev_quarter", "2026-01-05", "2025-10-01", "2025-12-31")]
    [InlineData("this_year", "2026-01-01", "2025-01-01", "2025-12-31")]
    [InlineData("prev_year", "2026-06-30", "2025-01-01", "2025-12-31")]
    public void Period_ranges(string period, string run, string from, string to)
        => Assert.Equal((DateTime.Parse(from), DateTime.Parse(to)), ReportScheduleRules.Range(period, DateTime.Parse(run)));

    [Fact]
    public void Next_run()
    {
        var now = new DateTime(2026, 12, 14, 8, 30, 0);   // thứ Hai 08:30
        Assert.Equal(new DateTime(2026, 12, 15, 7, 0, 0), ReportScheduleRules.NextRun(S(hour: 7), now));
        Assert.Equal(new DateTime(2026, 12, 14, 9, 0, 0), ReportScheduleRules.NextRun(S(hour: 9), now));
        Assert.Equal(new DateTime(2026, 12, 15, 8, 0, 0), ReportScheduleRules.NextRun(S(hour: 8), new DateTime(2026, 12, 14, 8, 0, 0)));  // đúng giờ → lần sau
        Assert.Equal(new DateTime(2026, 12, 21, 8, 0, 0), ReportScheduleRules.NextRun(S("weekly", wd: 1, hour: 8), now));   // thứ Hai tuần sau
        Assert.Equal(new DateTime(2026, 12, 20, 8, 0, 0), ReportScheduleRules.NextRun(S("weekly", wd: 7, hour: 8), now));   // Chủ nhật
        Assert.Equal(new DateTime(2027, 1, 1, 6, 0, 0), ReportScheduleRules.NextRun(S("monthly", md: 1, hour: 6), now));
        Assert.Equal(new DateTime(2026, 12, 28, 6, 0, 0), ReportScheduleRules.NextRun(S("monthly", md: 28, hour: 6), now));
        // giờ Việt Nam → UTC (−7 giờ)
        Assert.Equal(new DateTime(2026, 12, 15, 0, 0, 0), ReportScheduleService.NextRunUtc(S(hour: 7), new DateTime(2026, 12, 14, 1, 30, 0, DateTimeKind.Utc)));
    }

    [Fact]
    public void Validate_spec()
    {
        var v = ReportScheduleRules.Validate(S("weekly", wd: 3, md: 5, name: "  Tuần  ", to: [" a@b.vn ", "A@B.vn", "c@d.vn"]));
        Assert.Equal(("Tuần", 3, (int?)null), (v.Name, v.Weekday!.Value, v.MonthDay));
        Assert.Equal(["a@b.vn", "c@d.vn"], v.Recipients);
        Assert.Null(ReportScheduleRules.Validate(S(wd: 3)).Weekday);   // hằng ngày bỏ ngày trong tuần
        Assert.Throws<ErpException>(() => ReportScheduleRules.Validate(S("weekly")));
        Assert.Throws<ErpException>(() => ReportScheduleRules.Validate(S("monthly", md: 31)));
        Assert.Throws<ErpException>(() => ReportScheduleRules.Validate(S(hour: 24)));
        Assert.Throws<ErpException>(() => ReportScheduleRules.Validate(S(period: "yesterday")));
        Assert.Throws<ErpException>(() => ReportScheduleRules.Validate(S(fmt: "csv")));
        Assert.Throws<ErpException>(() => ReportScheduleRules.Validate(S(name: " ")));
        Assert.Throws<ErpException>(() => ReportScheduleRules.Validate(S(to: ["khong-phai-email"])));
        Assert.Throws<ErpException>(() => ReportScheduleRules.Validate(S(to: Enumerable.Range(1, 21).Select(i => $"u{i}@x.vn").ToArray())));
        Assert.Throws<ErpException>(() => ReportScheduleRules.Validate(S("hourly")));
    }

    [Fact]
    public void Body_sets_period_and_names()
    {
        var b = ReportScheduleService.Body("""{"query":{"group1":"item","from":"2020-01-01"},"columns":["label"],"subtitle_suffix":" · Cộng nhóm theo mặt hàng"}""",
            "Doanh số", "Doanh số bán hàng phân tích", "pdf", new DateTime(2026, 11, 1), new DateTime(2026, 11, 30));
        Assert.Equal("2026-11-01", b.GetProperty("query").GetProperty("from").GetString());
        Assert.Equal("2026-11-30", b.GetProperty("query").GetProperty("to").GetString());
        Assert.Equal("item", b.GetProperty("query").GetProperty("group1").GetString());
        Assert.Equal("pdf", b.GetProperty("format").GetString());
        Assert.Equal("DOANH SỐ BÁN HÀNG PHÂN TÍCH", b.GetProperty("title").GetString());
        Assert.Equal("Từ ngày 01/11/2026 đến ngày 30/11/2026 · Cộng nhóm theo mặt hàng", b.GetProperty("subtitle").GetString());
        Assert.Equal("Doanh số 2026-11-01_2026-11-30", b.GetProperty("file_name").GetString());
    }
}
