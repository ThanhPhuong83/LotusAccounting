namespace ScarletSails.Erp.Api.Domain;

/// <summary>Cấu hình nhắc duyệt quá hạn (207) — mọi ngưỡng do đơn vị đặt.</summary>
public sealed class ApprovalReminderSettings
{
    public int CompanyId { get; set; }
    public bool Enabled { get; set; }
    public int OverdueHours { get; set; } = 24;
    public int RepeatHours { get; set; } = 24;
    public int MaxReminders { get; set; } = 3;
    public bool Escalate { get; set; }
    public int EscalateAfter { get; set; } = 2;
    public int[] EscalateUserIds { get; set; } = [];
    public int SendFromHour { get; set; } = 8;
    public int SendToHour { get; set; } = 18;
    public bool WeekdaysOnly { get; set; } = true;
}

public static class ApprovalReminderRules
{
    public static List<string> Validate(ApprovalReminderSettings s)
    {
        var e = new List<string>();
        if (s.OverdueHours is < 1 or > 720) e.Add("Quá hạn sau từ 1 đến 720 giờ.");
        if (s.RepeatHours is < 1 or > 720) e.Add("Nhắc lại sau từ 1 đến 720 giờ.");
        if (s.MaxReminders is < 1 or > 20) e.Add("Số lần nhắc tối đa từ 1 đến 20.");
        if (s.SendFromHour is < 0 or > 23 || s.SendToHour is < 1 or > 24 || s.SendFromHour >= s.SendToHour) e.Add("Khung giờ gửi không hợp lệ (từ giờ phải trước đến giờ).");
        if (s.Escalate)
        {
            if (s.EscalateAfter < 1 || s.EscalateAfter > s.MaxReminders) e.Add("Báo lên sau số lần nhắc phải từ 1 đến số lần nhắc tối đa.");
            if (s.EscalateUserIds.Length == 0) e.Add("Chọn người nhận báo lên.");
        }
        return e;
    }

    /// <summary>Trong khung giờ gửi (giờ Việt Nam); tuỳ chọn bỏ thứ Bảy, Chủ nhật.</summary>
    public static bool InWindow(DateTime vnNow, ApprovalReminderSettings s)
        => !(s.WeekdaysOnly && vnNow.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) && vnNow.Hour >= s.SendFromHour && vnNow.Hour < s.SendToHour;

    /// <summary>
    /// Có nhắc cấp đang chờ không: đã chờ ≥ quá hạn, chưa đủ số lần, lần nhắc trước (nếu có) cách ≥ số giờ nhắc lại.
    /// attempts = số lần đã nhắc cấp này (kể cả lần lỗi / bỏ qua).
    /// </summary>
    public static bool ShouldRemind(DateTime now, DateTime levelSince, int attempts, DateTime? lastAt, ApprovalReminderSettings s)
        => now - levelSince >= TimeSpan.FromHours(s.OverdueHours) && attempts < s.MaxReminders
           && (lastAt is null || now - lastAt.Value >= TimeSpan.FromHours(s.RepeatHours));

    /// <summary>Báo lên một lần mỗi cấp khi số lần đã nhắc ≥ ngưỡng.</summary>
    public static bool ShouldEscalate(int attempts, bool escalated, ApprovalReminderSettings s)
        => s.Escalate && !escalated && attempts >= s.EscalateAfter;

    /// <summary>Số giờ chờ hiển thị: "5 giờ", "2 ngày 3 giờ".</summary>
    public static string WaitLabel(double hours)
    {
        var h = (int)Math.Floor(Math.Max(0, hours));
        return h < 24 ? $"{h} giờ" : h % 24 == 0 ? $"{h / 24} ngày" : $"{h / 24} ngày {h % 24} giờ";
    }
}
