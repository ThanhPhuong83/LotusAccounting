using ScarletSails.Erp.Api.Domain;
using Xunit;

namespace ScarletSails.Erp.Tests;

public class RecurringMailTests
{
    private static RecurringMail.Person P(int id, string? email, bool active = true, bool company = true) => new(id, $"User {id}", email, active, company);

    [Fact]
    public void Owner_gets_the_mail_otherwise_company_admins()
    {
        RecurringMail.Person[] admins = [P(1, "admin@a.vn"), P(2, "ADMIN@a.vn"), P(3, "khoa@a.vn", active: false), P(4, "khac@b.vn", company: false), P(5, null)];
        Assert.Equal([10], RecurringMail.Recipients(P(10, "kt@a.vn"), admins).Select(p => p.Id));
        // Người lưu mẫu bị khoá / không có email / không còn vào được đơn vị → quản trị còn hoạt động, có email, vào được đơn vị (trùng email gửi một lần).
        Assert.Equal([1], RecurringMail.Recipients(P(10, "kt@a.vn", active: false), admins).Select(p => p.Id));
        Assert.Equal([1], RecurringMail.Recipients(P(10, "khong-phai-email"), admins).Select(p => p.Id));
        Assert.Equal([1], RecurringMail.Recipients(P(10, "kt@a.vn", company: false), admins).Select(p => p.Id));
        Assert.Equal([1], RecurringMail.Recipients(null, admins).Select(p => p.Id));
        Assert.Empty(RecurringMail.Recipients(null, [P(5, null)]));
    }

    [Fact]
    public void Mail_lists_each_failed_template_and_escapes_text()
    {
        RecurringMail.Failure[] one = [new(1, "Thuê <kho>", "BN", "Kỳ tháng 12/2026: Chưa có tỷ giá USD", 10)];
        var (subject, html) = RecurringMail.Build("Công ty A & B", "Kế toán", one, new DateTime(2026, 12, 9, 8, 5, 0), ownerFallback: false);
        Assert.Equal("Chứng từ định kỳ không tự lập được: Thuê <kho>", subject);
        Assert.Contains("Thuê &lt;kho&gt;", html);
        Assert.Contains("Công ty A &amp; B", html);
        Assert.Contains("Giấy báo nợ", html);
        Assert.Contains("08:05 09/12/2026", html);
        Assert.DoesNotContain("Thư gửi quản trị", html);

        RecurringMail.Failure[] two = [one[0], new(2, "Phí dịch vụ", "HD", "Vượt hạn mức nợ", 11)];
        (subject, html) = RecurringMail.Build("A", "Quản trị", two, DateTime.Now, ownerFallback: true);
        Assert.Equal("2 mẫu chứng từ định kỳ không tự lập được", subject);
        Assert.Contains("Hoá đơn bán hàng", html);
        Assert.Contains("Thư gửi quản trị", html);
    }
}
