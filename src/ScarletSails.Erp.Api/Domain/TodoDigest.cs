using System.Globalization;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>
/// Email tóm tắt Việc cần làm mỗi sáng: giờ Việt Nam, thứ 2 – thứ 7, từ giờ đã đặt đến trước 12h (lỡ buổi sáng thì bỏ qua ngày đó), mỗi ngày một lần;
/// ngày không có việc thì không gửi. Thư chia nhóm cần xử lý ngay / cần chú ý / để biết.
/// </summary>
public static class TodoDigest
{
    public sealed record Item(string Severity, string Title, string Detail, decimal? Amount);

    internal static readonly TimeZoneInfo Vn = FindVn();

    private static TimeZoneInfo FindVn()
    {
        foreach (var id in new[] { "Asia/Ho_Chi_Minh", "SE Asia Standard Time" })
            try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
            catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException) { }
        return TimeZoneInfo.CreateCustomTimeZone("VN", TimeSpan.FromHours(7), "Việt Nam", "Việt Nam");
    }

    /// <summary>Giờ Việt Nam (máy chủ có thể chạy giờ UTC).</summary>
    public static DateTime VnNow(DateTime utcNow) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utcNow, DateTimeKind.Utc), Vn);

    public static bool ShouldSend(DateTime vnNow, int hour, DateTime? lastRunDate)
        => vnNow.DayOfWeek != DayOfWeek.Sunday && vnNow.Hour >= hour && vnNow.Hour < 12 && lastRunDate?.Date != vnNow.Date;

    private static readonly (string Key, string Label, string Color)[] Groups =
        [("high", "Cần xử lý ngay", "#b42318"), ("warn", "Cần chú ý", "#b54708"), ("info", "Để biết", "#475467")];

    public static (string Subject, string Html) Build(string company, string recipient, IReadOnlyList<Item> items, DateTime date)
    {
        static string E(string? s) => (s ?? "").Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
        var vi = CultureInfo.GetCultureInfo("vi-VN");
        var high = items.Count(i => i.Severity == "high");
        var subject = $"Việc cần làm {date.ToString("dd'/'MM", CultureInfo.InvariantCulture)} — {company}: {items.Count} việc" + (high > 0 ? $", {high} cần xử lý ngay" : "");
        var body = string.Concat(Groups.Select(g =>
        {
            var list = items.Where(i => i.Severity == g.Key).ToList();
            if (list.Count == 0) return "";
            return $"<h3 style=\"margin:16px 0 6px;font-size:15px;color:{g.Color}\">{g.Label} ({list.Count})</h3><ul style=\"margin:0;padding-left:20px\">" +
                   string.Concat(list.Select(i => $"<li style=\"margin:4px 0\"><b>{E(i.Title)}</b>" +
                       (i.Amount is decimal a && a != 0 ? $" — {E(a.ToString("#,0", vi))} đ" : "") +
                       (string.IsNullOrWhiteSpace(i.Detail) ? "" : $"<br><span style=\"color:#555\">{E(i.Detail)}</span>") + "</li>")) + "</ul>";
        }));
        var html = $"<p>Chào {E(recipient)},</p>" +
                   $"<p>Việc cần làm của <b>{E(company)}</b> sáng {date.ToString("dddd, dd'/'MM'/'yyyy", vi)}:</p>" + body +
                   "<p style=\"margin-top:16px\">Xem chi tiết và mở màn xử lý ở <b>Tổng quan › Việc cần làm</b> trên Scarlet Sails ERP.</p>" +
                   "<p style=\"color:#888;font-size:12px\">Thư tự động mỗi sáng thứ 2 – thứ 7. Không muốn nhận: bấm tên tài khoản (góc phải) › bỏ chọn " +
                   "\"Nhận email việc cần làm mỗi sáng\".</p>";
        return (subject, html);
    }
}
