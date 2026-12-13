using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

/// <summary>Đăng nhập LDAP / AD (189): thoát bộ lọc (RFC 4515), cờ vô hiệu AD, kiểm tra cấu hình.</summary>
public class LdapTests
{
    [Theory]
    [InlineData("nguyen.van.a", "nguyen.van.a")]
    [InlineData("*", "\\2a")]
    [InlineData("a)(uid=*", "a\\29\\28uid=\\2a")]
    [InlineData("dom\\user", "dom\\5cuser")]
    [InlineData("a\0b", "a\\00b")]
    public void Escapes_filter_values(string input, string expected) => Assert.Equal(expected, LdapRules.EscapeFilter(input));

    [Fact]
    public void Builds_filter_from_settings()
    {
        Assert.Equal("(&(objectClass=user)(sAMAccountName=t\\2a))", LdapRules.UserFilter(new LdapSettings(), " t* "));
        Assert.Equal("(|(uid=a)(mail=a))", LdapRules.UserFilter(new LdapSettings { UserFilter = "(|(uid={0})(mail={0}))" }, "a"));
    }

    [Theory]
    [InlineData("512", false)]
    [InlineData("514", true)]      // NORMAL_ACCOUNT | ACCOUNTDISABLE
    [InlineData("66050", true)]    // + DONT_EXPIRE_PASSWORD
    [InlineData(null, false)]
    [InlineData("x", false)]
    public void Ad_disabled_flag(string? uac, bool expected) => Assert.Equal(expected, LdapRules.IsDisabled(uac));

    private static LdapSettings Ok() => new() { Enabled = true, Host = "dc1.lotus.local", Port = 636, UseSsl = true, BaseDn = "dc=lotus,dc=local" };

    [Fact]
    public void Validates_settings()
    {
        Assert.Empty(LdapRules.Validate(Ok()));
        Assert.Empty(LdapRules.Validate(new LdapSettings()));   // tắt, chưa nhập gì: được
        Assert.NotEmpty(LdapRules.Validate(new LdapSettings { Enabled = true }));
        var s = Ok(); s.Host = "ldaps://dc1:636"; Assert.NotEmpty(LdapRules.Validate(s));
        s = Ok(); s.Port = 0; Assert.NotEmpty(LdapRules.Validate(s));
        s = Ok(); s.MatchBy = "phone"; Assert.NotEmpty(LdapRules.Validate(s));
        s = Ok(); s.UserFilter = "(uid=x)"; Assert.NotEmpty(LdapRules.Validate(s));
        s = Ok(); s.UserFilter = "(&(uid={0})"; Assert.NotEmpty(LdapRules.Validate(s));
        s = Ok(); s.UserFilter = "uid={0}"; Assert.NotEmpty(LdapRules.Validate(s));
        s = Ok(); s.UsernameAttr = "sam account"; Assert.NotEmpty(LdapRules.Validate(s));
        s = Ok(); s.Host = "10.0.0.5"; s.UserFilter = "(&(objectClass=person)(uid={0}))"; s.UsernameAttr = "uid"; Assert.Empty(LdapRules.Validate(s));
    }
}
