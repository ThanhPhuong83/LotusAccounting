using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Tests;

/// <summary>Lịch hỏi trợ lý AI (220): kiểm nhập, lần chạy kế tiếp, mô tả.</summary>
public class AiScheduleTests
{
    private static AiScheduleInput I(string freq = "daily", int? wd = null, int? md = null, int hour = 8, string? name = "Cong no", string? prompt = "Cong no qua han?")
        => new(name, prompt, freq, wd, md, hour);

    private static string Err(AiScheduleInput i) => Assert.Throws<ErpException>(() => AiScheduleRules.Validate(i)).Message;

    [Fact]
    public void Validate_and_normalize()
    {
        var v = AiScheduleRules.Validate(I("weekly", wd: 1, md: 5, name: "  Sang thu Hai  ", prompt: "  Tong hop  "));
        Assert.Equal("Sang thu Hai", v.Name);
        Assert.Equal("Tong hop", v.Prompt);
        Assert.Equal(1, v.Weekday);
        Assert.Null(v.MonthDay);   // ngày trong tháng chỉ cho hằng tháng
        Assert.Null(AiScheduleRules.Validate(I("daily", wd: 3)).Weekday);
        Assert.Contains("tên lịch", Err(I(name: " ")));
        Assert.Contains("câu hỏi", Err(I(prompt: "")));
        Assert.Contains("2.000", Err(I(prompt: new string('x', 2001))));
        Assert.Contains("Tần suất", Err(I("hourly")));
        Assert.Contains("0 đến 23", Err(I(hour: 24)));
        Assert.Contains("ngày trong tuần", Err(I("weekly")));
        Assert.Contains("ngày trong tuần", Err(I("weekly", wd: 8)));
        Assert.Contains("1 đến 28", Err(I("monthly", md: 31)));
    }

    [Fact]
    public void Next_run_follows_vietnam_time()
    {
        var mon = new DateTime(2026, 12, 14, 9, 0, 0);   // thứ Hai 9:00
        Assert.Equal(new DateTime(2026, 12, 15, 8, 0, 0), AiScheduleRules.NextRun(I(), mon));
        Assert.Equal(new DateTime(2026, 12, 14, 10, 0, 0), AiScheduleRules.NextRun(I(hour: 10), mon));
        Assert.Equal(new DateTime(2026, 12, 21, 8, 0, 0), AiScheduleRules.NextRun(I("weekly", wd: 1), mon));
        Assert.Equal(new DateTime(2026, 12, 18, 8, 0, 0), AiScheduleRules.NextRun(I("weekly", wd: 5), mon));
        Assert.Equal(new DateTime(2027, 1, 5, 8, 0, 0), AiScheduleRules.NextRun(I("monthly", md: 5), mon));
    }

    [Fact]
    public void Describe_and_labels()
    {
        Assert.Equal("Hằng ngày lúc 8:00", AiScheduleRules.Describe("daily", null, null, 8));
        Assert.Equal("Hằng tuần thứ Hai lúc 7:00", AiScheduleRules.Describe("weekly", 1, null, 7));
        Assert.Equal("Hằng tuần Chủ nhật lúc 7:00", AiScheduleRules.Describe("weekly", 7, null, 7));
        Assert.Equal("Hằng tháng ngày 5 lúc 17:00", AiScheduleRules.Describe("monthly", null, 5, 17));
        Assert.All(new[] { "ok", "error", "paused", "busy" }, s => Assert.True(AiScheduleRules.StatusLabels.ContainsKey(s)));
        Assert.Contains("không có mặt", AiScheduleRules.ScheduledNote);
    }

    [Fact]
    public void Notify_and_mail()
    {
        Assert.Equal("actions", AiScheduleRules.Validate(I()).Notify);
        Assert.Equal("always", AiScheduleRules.Validate(I() with { Notify = "always" }).Notify);
        Assert.Contains("Gửi email kết quả", Err(I() with { Notify = "sms" }));
        Assert.False(AiScheduleRules.ShouldNotify("none", 3));
        Assert.False(AiScheduleRules.ShouldNotify("actions", 0));
        Assert.True(AiScheduleRules.ShouldNotify("actions", 1));
        Assert.True(AiScheduleRules.ShouldNotify("always", 0));

        var (subject, html) = AiScheduleRules.Mail("Cong no <sang>", "Cong ty A", new DateTime(2026, 12, 14, 8, 5, 0), "Tìm được\n<script>x</script>", 2, "https://erp.congty.vn");
        Assert.Contains("Tìm được", html);
        Assert.Equal("[Lịch hỏi trợ lý] Cong no <sang> — 2 đề xuất chờ bạn duyệt", subject);
        Assert.Contains("Cong no &lt;sang&gt;", html);
        Assert.Contains("&lt;script&gt;", html);
        Assert.DoesNotContain("<script>", html);
        Assert.Contains("08:05 14/12/2026", html);
        Assert.Contains("https://erp.congty.vn/#/ai/assistant", html);
        Assert.Contains("2 đề xuất", html);
        var (s2, h2) = AiScheduleRules.Mail("X", "A", new DateTime(2026, 12, 14), new string('a', 25_000), 0, null);
        Assert.Equal("[Lịch hỏi trợ lý] X", s2);
        Assert.Contains("đã cắt bớt", h2);   // giữ nguyên chữ Việt
        Assert.DoesNotContain("href", h2);
    }
}
