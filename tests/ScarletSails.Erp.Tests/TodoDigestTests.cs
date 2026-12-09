using ScarletSails.Erp.Api.Domain;
using Xunit;

namespace ScarletSails.Erp.Tests;

public class TodoDigestTests
{
    [Fact]
    public void Sends_once_on_working_day_mornings_in_vietnam_time()
    {
        // 00:30 UTC thứ 4 09/12/2026 = 07:30 giờ Việt Nam.
        var vn = TodoDigest.VnNow(new DateTime(2026, 12, 9, 0, 30, 0, DateTimeKind.Utc));
        Assert.Equal(new DateTime(2026, 12, 9, 7, 30, 0), vn);
        Assert.True(TodoDigest.ShouldSend(vn, 7, null));
        Assert.True(TodoDigest.ShouldSend(vn, 7, new DateTime(2026, 12, 8)));
        Assert.False(TodoDigest.ShouldSend(vn, 7, new DateTime(2026, 12, 9)));          // hôm nay đã gửi
        Assert.False(TodoDigest.ShouldSend(vn, 8, null));                               // chưa tới giờ
        Assert.False(TodoDigest.ShouldSend(new DateTime(2026, 12, 9, 12, 5, 0), 7, null)); // lỡ buổi sáng → bỏ qua
        Assert.False(TodoDigest.ShouldSend(new DateTime(2026, 12, 13, 8, 0, 0), 7, null)); // chủ nhật
        Assert.True(TodoDigest.ShouldSend(new DateTime(2026, 12, 12, 8, 0, 0), 7, null));  // thứ 7
    }

    [Fact]
    public void Mail_groups_items_by_severity()
    {
        TodoDigest.Item[] items =
        [
            new("high", "2 khoản nợ quá hạn > 90 ngày", "Công ty <A>", 150_000_000),
            new("warn", "3 chứng từ chưa ghi sổ", "Cũ nhất ngày 01/12/2026.", null),
            new("info", "Đã lâu chưa kiểm kê quỹ", "", 0),
            new("high", "1 mẫu chứng từ định kỳ không tự lập được", "Thuê kho — thiếu tỷ giá", null),
        ];
        var (subject, html) = TodoDigest.Build("Công ty A & B", "Kế toán", items, new DateTime(2026, 12, 9));
        Assert.Equal("Việc cần làm 09/12 — Công ty A & B: 4 việc, 2 cần xử lý ngay", subject);
        Assert.Contains("Cần xử lý ngay (2)", html);
        Assert.Contains("Cần chú ý (1)", html);
        Assert.Contains("Để biết (1)", html);
        Assert.Contains("Công ty &lt;A&gt;", html);
        Assert.Contains("150.000.000 đ", html);
        Assert.Contains("Công ty A &amp; B", html);
        Assert.True(html.IndexOf("Cần xử lý ngay", StringComparison.Ordinal) < html.IndexOf("Cần chú ý", StringComparison.Ordinal));
        var (s2, _) = TodoDigest.Build("A", "B", [items[1]], new DateTime(2026, 12, 9));
        Assert.Equal("Việc cần làm 09/12 — A: 1 việc", s2);
    }
}
