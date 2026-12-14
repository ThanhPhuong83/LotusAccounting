using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

/// <summary>Điều khiển tác vụ nền trên màn hình (213): kiểm dữ liệu, chu kỳ áp dụng, thời gian chờ, tạm dừng không bị coi là quá hạn.</summary>
public class JobControlTests
{
    private static readonly DateTime Now = new(2026, 12, 14, 8, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Validate()
    {
        Assert.Empty(JobControlRules.Validate(false, null, null));
        Assert.Empty(JobControlRules.Validate(true, 3600, "Bảo trì máy chủ thư"));
        Assert.Contains(JobControlRules.Validate(true, null, " "), e => e.Contains("lý do"));
        Assert.Contains(JobControlRules.Validate(false, 4, null), e => e.Contains("5 giây"));
        Assert.Contains(JobControlRules.Validate(false, 604801, null), e => e.Contains("7 ngày"));
        Assert.Contains(JobControlRules.Validate(false, null, new string('x', 301)), e => e.Contains("300"));
    }

    [Fact]
    public void Effective_and_default()
    {
        Assert.Equal(TimeSpan.FromMinutes(15), JobControlRules.Effective(TimeSpan.FromMinutes(15), null));
        Assert.Equal(TimeSpan.FromSeconds(90), JobControlRules.Effective(TimeSpan.FromMinutes(15), 90));
        Assert.True(JobControlRules.IsDefault(false, null, "  "));
        Assert.False(JobControlRules.IsDefault(false, 60, null));
        Assert.False(JobControlRules.IsDefault(false, null, "ghi chú"));
    }

    [Fact]
    public void Remaining_recomputes_with_new_interval()
    {
        var last = Now.AddMinutes(-10);
        Assert.Equal(TimeSpan.FromMinutes(5), JobControlRules.Remaining(last, TimeSpan.FromMinutes(15), false, Now));
        Assert.Equal(TimeSpan.Zero, JobControlRules.Remaining(last, TimeSpan.FromMinutes(5), false, Now));
        Assert.Null(JobControlRules.Remaining(last, TimeSpan.FromMinutes(5), true, Now));
        Assert.Equal(TimeSpan.Zero, JobControlRules.Remaining(DateTime.MinValue, TimeSpan.FromDays(7), false, Now));
    }

    [Fact]
    public void Paused_job_is_not_overdue_and_reported_ok()
    {
        var st = new JobStatusRow { LastStartedAt = Now.AddDays(-2), LastStatus = "ok", LastFinishedAt = Now.AddDays(-2) };
        var paused = new JobView("a", "Tác vụ a", "", TimeSpan.FromMinutes(15), true, null, st, true, "Bảo trì");
        var running = new JobView("b", "Tác vụ b", "", TimeSpan.FromMinutes(15), true, null, st);
        Assert.False(OpsRules.Overdue(paused, Now, Now.AddDays(-3)));
        Assert.True(OpsRules.Overdue(running, Now, Now.AddDays(-3)));
        var list = OpsRules.Evaluate(new OpsSnapshot(null, null, null, [paused, running], 0, [], Now.AddDays(-3)), new OpsSettings(), Now);
        var c = list.Single(x => x.Key == "job:a");
        Assert.Equal(OpsRules.Ok, c.Level);
        Assert.Contains("Tạm dừng", c.Message);
        Assert.Contains("Bảo trì", c.Message);
        Assert.Equal(OpsRules.Warn, list.Single(x => x.Key == "job:b").Level);
    }
}
