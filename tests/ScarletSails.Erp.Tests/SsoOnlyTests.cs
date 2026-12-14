using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

/// <summary>SSO bắt buộc (214).</summary>
public class SsoOnlyTests
{
    [Theory]
    [InlineData(false, false, false, true, false)]   // chưa bật
    [InlineData(true, false, false, false, false)]   // chưa gắn / nhà cung cấp tắt
    [InlineData(true, false, false, true, true)]     // người dùng đã gắn
    [InlineData(true, false, true, true, false)]     // quản trị được miễn
    [InlineData(true, true, true, true, true)]       // áp cả quản trị
    public void Blocks(bool ssoOnly, bool admins, bool isAdmin, bool linked, bool expected)
        => Assert.Equal(expected, SsoOnlyRules.Blocks(ssoOnly, admins, isAdmin, linked));

    [Fact]
    public void Message_names_providers()
    {
        var m = SsoOnlyRules.Message(["Microsoft 365", "Google"]);
        Assert.Contains("\"Microsoft 365\" / \"Google\"", m);
        Assert.Contains("SSO", m);
        Assert.Equal("Tài khoản bắt buộc đăng nhập SSO nhưng dùng mật khẩu", LoginRules.FailureLabels["sso_only"]);
    }
}
