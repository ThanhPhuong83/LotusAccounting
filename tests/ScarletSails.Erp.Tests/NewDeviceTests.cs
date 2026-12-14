using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

/// <summary>Báo đăng nhập từ thiết bị mới (212).</summary>
public class NewDeviceTests
{
    private const string Chrome = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0 Safari/537.36";

    [Fact]
    public void Hash_uses_device_id_then_falls_back_to_user_agent()
    {
        var a = DeviceRules.Hash("0123456789abcdef0123456789abcdef", Chrome);
        Assert.Equal(64, a.Length);
        Assert.Equal(a, DeviceRules.Hash(" 0123456789abcdef0123456789abcdef ", "khác"));
        Assert.NotEqual(a, DeviceRules.Hash("fedcba9876543210fedcba9876543210", Chrome));
        // Không có mã / mã quá ngắn → theo trình duyệt.
        Assert.Equal(DeviceRules.Hash(null, Chrome), DeviceRules.Hash("abc", Chrome));
        Assert.NotEqual(DeviceRules.Hash(null, Chrome), DeviceRules.Hash(null, "curl/8"));
        Assert.Equal(DeviceRules.Hash("", null), DeviceRules.Hash(null, ""));
    }

    [Fact]
    public void Alert_only_for_unknown_device_of_account_with_other_devices()
    {
        Assert.True(DeviceRules.ShouldAlert(true, false, 1));
        Assert.False(DeviceRules.ShouldAlert(true, false, 0));
        Assert.False(DeviceRules.ShouldAlert(true, true, 3));
        Assert.False(DeviceRules.ShouldAlert(false, false, 2));
    }

    [Fact]
    public void Describe_and_method_labels()
    {
        Assert.Equal("Chrome trên Windows", DeviceRules.Describe(Chrome));
        Assert.Equal("không rõ", DeviceRules.Describe(null));
        Assert.Equal("Edge trên Windows", DeviceRules.Describe(Chrome + " Edg/131.0"));
        Assert.Equal("mật khẩu", DeviceRules.MethodLabel("password"));
        Assert.Equal("mật khẩu + xác thực 2 lớp", DeviceRules.MethodLabel("mfa-totp"));
        Assert.Equal("thư mục công ty + xác thực 2 lớp", DeviceRules.MethodLabel("ldap-mfa-email"));
        Assert.Equal("thư mục công ty (thiết bị tin cậy)", DeviceRules.MethodLabel("ldap-trusted-device"));
        Assert.Equal("đăng nhập một lần (SSO)", DeviceRules.MethodLabel("sso"));
    }

    [Fact]
    public void Policy_requires_mail_company_when_alert_on()
    {
        var ok = LoginPolicy.Default;
        Assert.Empty(LoginRules.ValidatePolicy(ok with { NewDeviceAlert = true, DeviceAlertCompanyId = 1 }));
        Assert.Contains(LoginRules.ValidatePolicy(ok with { NewDeviceAlert = true }), e => e.Contains("thiết bị mới"));
        Assert.Empty(LoginRules.ValidatePolicy(ok with { DeviceAlertCompanyId = null }));
    }
}
