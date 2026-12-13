using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

/// <summary>Phiên đăng nhập, khoá tài khoản do đăng nhập sai (181).</summary>
public class LoginSecurityTests
{
    private static readonly DateTime Now = new(2026, 12, 13, 8, 0, 0, DateTimeKind.Utc);

    private static LoginSessionState S(int seenMinAgo = 1, int expiresInHours = 5, bool loggedOut = false, string? revoked = null, bool active = true) =>
        new(Now.AddMinutes(-seenMinAgo), Now.AddHours(expiresInHours), loggedOut ? Now.AddMinutes(-1) : null, revoked is null ? null : Now.AddMinutes(-2), revoked, active);

    [Fact]
    public void Session_end_reasons_in_order()
    {
        var p = LoginPolicy.Default;
        Assert.Null(LoginRules.EndReason(S(), p, Now));
        Assert.Equal("logout", LoginRules.EndReason(S(loggedOut: true, revoked: "admin"), p, Now));
        Assert.Equal("new-login", LoginRules.EndReason(S(revoked: "new-login", active: false), p, Now));
        Assert.Equal("disabled", LoginRules.EndReason(S(active: false), p, Now));
        Assert.Equal("expired", LoginRules.EndReason(S(expiresInHours: 0), p, Now));
        // Không giới hạn thời gian không thao tác (0) → phiên để lâu vẫn dùng được tới khi hết hạn.
        Assert.Null(LoginRules.EndReason(S(seenMinAgo: 240), p, Now));
        Assert.Equal("idle", LoginRules.EndReason(S(seenMinAgo: 31), p with { IdleMinutes = 30 }, Now));
        Assert.Null(LoginRules.EndReason(S(seenMinAgo: 29), p with { IdleMinutes = 30 }, Now));
    }

    [Fact]
    public void Lock_after_max_failed()
    {
        var p = LoginPolicy.Default;   // 5 lần, khoá 10 phút
        var r = LoginRules.AfterFailure(3, p, Now);
        Assert.Equal((4, (DateTime?)null, (DateTime?)null, false), r);
        r = LoginRules.AfterFailure(4, p, Now);
        Assert.True(r.Locked);
        Assert.Equal(Now, r.LockedAt);
        Assert.Equal(Now.AddMinutes(10), r.LockedUntil);
        // Khoá đến khi quản trị mở.
        r = LoginRules.AfterFailure(4, p with { LockMinutes = 0 }, Now);
        Assert.True(r.Locked);
        Assert.Null(r.LockedUntil);
    }

    [Fact]
    public void Is_locked()
    {
        Assert.False(LoginRules.IsLocked(null, null, Now));
        Assert.True(LoginRules.IsLocked(Now.AddMinutes(-1), null, Now));
        Assert.True(LoginRules.IsLocked(Now.AddMinutes(-1), Now.AddMinutes(5), Now));
        Assert.False(LoginRules.IsLocked(Now.AddMinutes(-20), Now.AddMinutes(-10), Now));
        Assert.Contains("liên hệ quản trị", LoginRules.LockedMessage(null));
        Assert.Contains("thử lại sau", LoginRules.LockedMessage(Now));
    }

    [Fact]
    public void Policy_validation()
    {
        Assert.Empty(LoginRules.ValidatePolicy(LoginPolicy.Default));
        Assert.Empty(LoginRules.ValidatePolicy(LoginPolicy.Default with { IdleMinutes = 30, LockMinutes = 0 }));
        var errs = LoginRules.ValidatePolicy(new LoginPolicy(true, 0, 3, 2, -1, 10));
        Assert.Equal(6, errs.Count);   // giờ phiên, không thao tác < 5, không thao tác > thời hạn, số lần sai, thời gian khoá, ngày giữ
        Assert.Contains(LoginRules.ValidatePolicy(LoginPolicy.Default with { SessionHours = 1, IdleMinutes = 90 }), e => e.Contains("không lớn hơn thời hạn phiên"));
    }

    [Fact]
    public void Messages_per_reason()
    {
        Assert.Contains("nơi khác", LoginRules.EndMessage("new-login", 0));
        Assert.Contains("30 phút", LoginRules.EndMessage("idle", 30));
        Assert.Contains("quản trị", LoginRules.EndMessage("admin", 0));
        Assert.Contains("hết hạn", LoginRules.EndMessage("expired", 0));
    }
}
