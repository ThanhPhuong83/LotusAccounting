using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

/// <summary>Chính sách mật khẩu (184): mặc định giữ quy tắc cũ, nhóm ký tự, mật khẩu phổ biến, hết hạn / nhắc, kiểm tra tham số.</summary>
public class PasswordPolicyTests
{
    [Theory]   // mặc định = quy tắc trước 184: tối thiểu 8 ký tự, có chữ và số
    [InlineData("abc12345", true)]
    [InlineData("Admin@123", true)]
    [InlineData("abcdefgh", false)]
    [InlineData("12345678", false)]
    [InlineData("abc1234", false)]
    public void Default_keeps_pre_184_rule(string pw, bool ok) => Assert.Equal(ok, PasswordRules.Check(pw, PasswordPolicy.Default).Count == 0);

    [Fact]
    public void Default_policy_changes_nothing()
    {
        var p = PasswordPolicy.Default;
        Assert.Equal(8, p.MinLength);
        Assert.Equal(0, p.ExpireDays);
        Assert.Equal(0, p.History);
        Assert.False(p.BlockCommon);
        Assert.True(p.ForceChange);
        Assert.Equal("Tối thiểu 8 ký tự, gồm chữ và số.", PasswordRules.Describe(p));
    }

    [Fact]
    public void Character_classes_are_reported_together()
    {
        var p = new PasswordPolicy { MinLength = 12, RequireUpper = true, RequireLower = true, RequireDigit = true, RequireSpecial = true };
        var errs = PasswordRules.Check("abcdefgh", p);
        Assert.Contains("Mật khẩu tối thiểu 12 ký tự.", errs);
        Assert.Contains(errs, e => e.StartsWith("Mật khẩu phải có chữ hoa, chữ số, ký tự đặc biệt"));
        Assert.Empty(PasswordRules.Check("Ngân-hàng-2026", p));   // chữ tiếng Việt có dấu tính là chữ hoa / thường
        Assert.Equal("Tối thiểu 12 ký tự, gồm chữ hoa, chữ thường, số và ký tự đặc biệt.", PasswordRules.Describe(p));
    }

    [Fact]
    public void Length_limits_and_spaces()
    {
        var p = PasswordPolicy.Default;
        Assert.Contains($"Mật khẩu tối đa {PasswordRules.MaxLength} ký tự.", PasswordRules.Check(new string('a', 128) + "1", p));
        Assert.Contains("Mật khẩu không bắt đầu hoặc kết thúc bằng dấu cách.", PasswordRules.Check(" abc12345", p));
        Assert.Empty(PasswordRules.Check("mot hai ba 123", p));
    }

    [Theory]
    [InlineData("password", true)]
    [InlineData("Password1!", true)]
    [InlineData("Admin@123", true)]
    [InlineData("12345678", true)]
    [InlineData("QWERTY123", true)]
    [InlineData("Xk9#mB2v!qLz", false)]
    [InlineData("Hoa-sen-tren-ho-2026", false)]
    public void Common_passwords(string pw, bool common) => Assert.Equal(common, PasswordRules.IsCommon(pw));

    [Fact]
    public void Common_list_is_packaged_and_only_checked_when_enabled()
    {
        Assert.True(PasswordRules.CommonCount > 9000);
        Assert.Empty(PasswordRules.Check("Admin@123", PasswordPolicy.Default));
        Assert.Contains(PasswordRules.Check("Admin@123", new PasswordPolicy { BlockCommon = true }), e => e.Contains("phổ biến"));
    }

    [Fact]
    public void Status_order_and_reminders()
    {
        var now = new DateTime(2026, 12, 13, 0, 0, 0, DateTimeKind.Utc);
        var p = new PasswordPolicy { ExpireDays = 90, RemindDays = 7 };
        Assert.Equal("ok", PasswordRules.Status(now.AddDays(-10), false, true, p, now).Status);
        var soon = PasswordRules.Status(now.AddDays(-85), false, true, p, now);
        Assert.Equal(("expiring", 5), (soon.Status, soon.DaysLeft!.Value));
        Assert.Equal("expired", PasswordRules.Status(now.AddDays(-90), false, true, p, now).Status);
        Assert.Equal("expired", PasswordRules.Status(now.AddDays(-200), false, false, p, now).Status);       // hết hạn trước không đạt
        Assert.Equal("weak", PasswordRules.Status(now.AddDays(-1), false, false, p, now).Status);
        Assert.Equal("must_change", PasswordRules.Status(now.AddDays(-200), true, false, p, now).Status);
        Assert.Equal("ok", PasswordRules.Status(now.AddDays(-1), false, null, p, now).Status);                // chưa kiểm → không nhắc
        var none = PasswordRules.Status(now.AddYears(-5), false, true, PasswordPolicy.Default, now);
        Assert.Equal("ok", none.Status);
        Assert.Null(none.ExpiresAt);
        Assert.Null(PasswordRules.Message(none));
        Assert.StartsWith("Mật khẩu sẽ hết hạn sau 5 ngày", PasswordRules.Message(soon));
    }

    [Fact]
    public void Policy_validation()
    {
        Assert.Empty(PasswordRules.ValidatePolicy(PasswordPolicy.Default));
        var errs = PasswordRules.ValidatePolicy(new PasswordPolicy { MinLength = 6, ExpireDays = 400, RemindDays = 0, History = 30 });
        Assert.Equal(4, errs.Count);
        Assert.Contains("Số ngày nhắc trước phải nhỏ hơn số ngày hết hạn.", PasswordRules.ValidatePolicy(new PasswordPolicy { ExpireDays = 7, RemindDays = 7 }));
    }
}
