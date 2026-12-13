using System.Text;
using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

/// <summary>Xác thực 2 lớp (182): TOTP theo RFC 6238, khi nào bắt buộc, phương thức, mã khôi phục, chính sách.</summary>
public class MfaTests
{
    private static readonly byte[] RfcKey = Encoding.ASCII.GetBytes("12345678901234567890");

    [Theory]   // Phụ lục B RFC 6238 (HMAC-SHA1, 8 chữ số)
    [InlineData(59L, "94287082")]
    [InlineData(1111111109L, "07081804")]
    [InlineData(1111111111L, "14050471")]
    [InlineData(1234567890L, "89005924")]
    [InlineData(2000000000L, "69279037")]
    [InlineData(20000000000L, "65353130")]
    public void Totp_matches_rfc6238_vectors(long unix, string expected)
        => Assert.Equal(expected, MfaRules.Code(RfcKey, unix / 30, 8));

    [Fact]
    public void Base32_roundtrip_and_known_value()
    {
        Assert.Equal("GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ", MfaRules.Base32Encode(RfcKey));
        Assert.Equal(RfcKey, MfaRules.Base32Decode("gezdgnbvgy3tqojqgezdgnbvgy3tqojq"));
        var s = MfaRules.NewSecret();
        Assert.Equal(32, s.Length);
        Assert.Equal(20, MfaRules.Base32Decode(s).Length);
    }

    [Fact]
    public void MatchStep_window_and_replay()
    {
        var secret = MfaRules.Base32Encode(RfcKey);
        var now = DateTimeOffset.FromUnixTimeSeconds(1234567890).UtcDateTime;
        var step = MfaRules.StepOf(now);
        string C(long st) => MfaRules.Code(RfcKey, st);
        Assert.Equal(step, MfaRules.MatchStep(secret, C(step), 0, now));
        Assert.Equal(step - 1, MfaRules.MatchStep(secret, C(step - 1), 0, now));   // lệch 30 giây vẫn nhận
        Assert.Equal(step + 1, MfaRules.MatchStep(secret, C(step + 1), 0, now));
        Assert.Equal(0, MfaRules.MatchStep(secret, C(step - 2), 0, now));          // lệch 60 giây: không nhận
        Assert.Equal(0, MfaRules.MatchStep(secret, C(step), step, now));           // mã đã dùng
        Assert.Equal(step, MfaRules.MatchStep(secret, C(step)[..3] + " " + C(step)[3..], 0, now));  // có khoảng trắng
        Assert.Equal(0, MfaRules.MatchStep(secret, "12345", 0, now));
        Assert.Equal(0, MfaRules.MatchStep(secret, null, 0, now));
    }

    [Fact]
    public void Required_by_mode()
    {
        var p = MfaPolicy.Default;
        Assert.False(MfaRules.Required(p, true, true, 1));                                       // tắt: không hỏi, kể cả đã cài
        var opt = p with { Mode = MfaRules.ModeOptional };
        Assert.False(MfaRules.Required(opt, false, true, 1));
        Assert.True(MfaRules.Required(opt, true, false, 2));                                     // tự bật
        Assert.False(MfaRules.Required(opt with { AllowTotp = false }, true, false, 2));        // chính sách không cho ứng dụng
        var roles = p with { Mode = MfaRules.ModeRoles, RoleIds = [3], Admins = true };
        Assert.True(MfaRules.Required(roles, false, true, 1));
        Assert.True(MfaRules.Required(roles, false, false, 3));
        Assert.False(MfaRules.Required(roles, false, false, 2));
        Assert.False(MfaRules.Required(roles with { Admins = false }, false, true, 1));
        Assert.False(MfaRules.Required(roles, false, false, null));
        Assert.True(MfaRules.Required(p with { Mode = MfaRules.ModeAll }, false, false, null));
        Assert.True(MfaRules.Mandatory(roles, false, 3));
        Assert.False(MfaRules.Mandatory(opt, true, 1));
    }

    [Fact]
    public void Methods_offered()
    {
        var p = MfaPolicy.Default with { Mode = MfaRules.ModeAll };
        Assert.Equal(["totp", "email", "recovery"], MfaRules.Methods(p, true, true, 3));
        Assert.Equal(["totp", "email"], MfaRules.Methods(p, true, true, 0));
        Assert.Equal(["email"], MfaRules.Methods(p, false, true, 0));
        Assert.Empty(MfaRules.Methods(p, false, false, 0));
        Assert.Equal(["totp", "recovery"], MfaRules.Methods(p with { AllowEmail = false }, true, true, 2));
        Assert.Equal(["email"], MfaRules.Methods(p with { AllowTotp = false }, true, true, 2));
    }

    [Fact]
    public void Recovery_codes_format_and_normalize()
    {
        var codes = MfaRules.NewRecoveryCodes();
        Assert.Equal(10, codes.Count);
        Assert.Equal(10, codes.Distinct().Count());
        Assert.All(codes, c => Assert.Matches("^[a-hjkmnp-z2-9]{5}-[a-hjkmnp-z2-9]{5}$", c));
        Assert.Equal("abcdefghjk", MfaRules.NormalizeRecovery(" ABCDE-fghjk "));
        Assert.True(MfaRules.HashEquals(MfaRules.Hash("abc"), "abc"));
        Assert.False(MfaRules.HashEquals(MfaRules.Hash("abc"), "abd"));
        Assert.False(MfaRules.HashEquals(null, "abc"));
        Assert.Matches("^[0-9]{6}$", MfaRules.NewEmailCode());
    }

    [Fact]
    public void Mask_email_and_otpauth()
    {
        Assert.Equal("n***@c***.com", MfaRules.MaskEmail("nguyen.van.a@congty.com"));
        Assert.Equal("a***@m***.vn", MfaRules.MaskEmail("ab@mail.com.vn"));
        Assert.Equal("***", MfaRules.MaskEmail("khongco"));
        var uri = MfaRules.OtpAuthUri("Scarlet Sails ERP", "ketoan1", "ABC");
        Assert.StartsWith("otpauth://totp/Scarlet%20Sails%20ERP:ketoan1?secret=ABC&issuer=Scarlet%20Sails%20ERP", uri);
        Assert.Contains("digits=6&period=30", uri);
    }

    [Fact]
    public void Policy_validation()
    {
        Assert.Empty(MfaRules.ValidatePolicy(MfaPolicy.Default));
        var p = MfaPolicy.Default with { Mode = MfaRules.ModeRoles, Admins = false, AllowTotp = false, AllowEmail = false, TrustedDays = 400 };
        Assert.Equal(3, MfaRules.ValidatePolicy(p).Count);
        Assert.Single(MfaRules.ValidatePolicy(MfaPolicy.Default with { Mode = "x", AllowEmail = false }));
        // Cho nhận mã email thì phải chọn đơn vị có cấu hình thư
        Assert.Single(MfaRules.ValidatePolicy(MfaPolicy.Default with { Mode = MfaRules.ModeAll }));
        Assert.Empty(MfaRules.ValidatePolicy(MfaPolicy.Default with { Mode = MfaRules.ModeAll, MailCompanyId = 1 }));
        Assert.Empty(MfaRules.ValidatePolicy(MfaPolicy.Default with { Mode = MfaRules.ModeAll, AllowEmail = false }));
    }
}
