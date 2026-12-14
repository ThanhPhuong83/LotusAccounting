using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

public class ApprovalReminderTests
{
    private static ApprovalReminderSettings S(Action<ApprovalReminderSettings>? f = null)
    {
        var s = new ApprovalReminderSettings { Enabled = true, OverdueHours = 24, RepeatHours = 12, MaxReminders = 3, EscalateAfter = 2 };
        f?.Invoke(s);
        return s;
    }

    private static readonly DateTime Now = new(2026, 12, 14, 3, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Default_settings_valid() => Assert.Empty(ApprovalReminderRules.Validate(new ApprovalReminderSettings()));

    [Theory]
    [InlineData(0, 12, 3, 8, 18, "Quá hạn sau")]
    [InlineData(24, 0, 3, 8, 18, "Nhắc lại sau")]
    [InlineData(24, 12, 0, 8, 18, "Số lần nhắc")]
    [InlineData(24, 12, 21, 8, 18, "Số lần nhắc")]
    [InlineData(24, 12, 3, 18, 8, "Khung giờ")]
    [InlineData(24, 12, 3, 8, 8, "Khung giờ")]
    [InlineData(721, 12, 3, 8, 18, "Quá hạn sau")]
    public void Validate_ranges(int overdue, int repeat, int max, int from, int to, string msg)
    {
        var e = ApprovalReminderRules.Validate(S(s => { s.OverdueHours = overdue; s.RepeatHours = repeat; s.MaxReminders = max; s.SendFromHour = from; s.SendToHour = to; }));
        Assert.Contains(e, x => x.Contains(msg));
    }

    [Fact]
    public void Escalate_needs_users_and_threshold_within_max()
    {
        Assert.Contains(ApprovalReminderRules.Validate(S(s => s.Escalate = true)), x => x.Contains("người nhận báo lên"));
        Assert.Contains(ApprovalReminderRules.Validate(S(s => { s.Escalate = true; s.EscalateUserIds = [1]; s.EscalateAfter = 4; })), x => x.Contains("Báo lên sau"));
        Assert.Empty(ApprovalReminderRules.Validate(S(s => { s.Escalate = true; s.EscalateUserIds = [1]; s.EscalateAfter = 3; })));
        // Tắt báo lên: không xét người nhận / ngưỡng.
        Assert.Empty(ApprovalReminderRules.Validate(S(s => s.EscalateAfter = 9)));
    }

    [Theory]
    [InlineData(2026, 12, 14, 8, true)]    // thứ Hai 8h
    [InlineData(2026, 12, 14, 7, false)]
    [InlineData(2026, 12, 14, 17, true)]
    [InlineData(2026, 12, 14, 18, false)]  // đến giờ không tính
    [InlineData(2026, 12, 19, 10, false)]  // thứ Bảy
    [InlineData(2026, 12, 20, 10, false)]  // Chủ nhật
    public void Window_weekdays(int y, int m, int d, int h, bool expected)
        => Assert.Equal(expected, ApprovalReminderRules.InWindow(new DateTime(y, m, d, h, 30, 0), S()));

    [Fact]
    public void Window_weekend_allowed_when_not_weekdays_only()
        => Assert.True(ApprovalReminderRules.InWindow(new DateTime(2026, 12, 20, 10, 0, 0), S(s => s.WeekdaysOnly = false)));

    [Fact]
    public void Remind_only_after_overdue()
    {
        Assert.False(ApprovalReminderRules.ShouldRemind(Now, Now.AddHours(-23.9), 0, null, S()));
        Assert.True(ApprovalReminderRules.ShouldRemind(Now, Now.AddHours(-24), 0, null, S()));
    }

    [Fact]
    public void Remind_repeats_after_repeat_hours_until_max()
    {
        var since = Now.AddDays(-5);
        Assert.False(ApprovalReminderRules.ShouldRemind(Now, since, 1, Now.AddHours(-11), S()));
        Assert.True(ApprovalReminderRules.ShouldRemind(Now, since, 1, Now.AddHours(-12), S()));
        Assert.True(ApprovalReminderRules.ShouldRemind(Now, since, 2, Now.AddHours(-30), S()));
        Assert.False(ApprovalReminderRules.ShouldRemind(Now, since, 3, Now.AddHours(-30), S()));
    }

    [Fact]
    public void Escalate_once_after_threshold()
    {
        var on = S(s => { s.Escalate = true; s.EscalateUserIds = [1]; });
        Assert.False(ApprovalReminderRules.ShouldEscalate(1, false, on));
        Assert.True(ApprovalReminderRules.ShouldEscalate(2, false, on));
        Assert.False(ApprovalReminderRules.ShouldEscalate(3, true, on));
        Assert.False(ApprovalReminderRules.ShouldEscalate(5, false, S()));
    }

    [Theory]
    [InlineData(0.5, "0 giờ")]
    [InlineData(5.9, "5 giờ")]
    [InlineData(24, "1 ngày")]
    [InlineData(51, "2 ngày 3 giờ")]
    [InlineData(-3, "0 giờ")]
    public void Wait_label(double h, string expected) => Assert.Equal(expected, ApprovalReminderRules.WaitLabel(h));
}
