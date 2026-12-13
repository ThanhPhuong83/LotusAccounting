using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

/// <summary>SSO OpenID Connect (190): kiểm cấu hình, tên miền, authority, scope, lấy danh tính từ claim, cách khớp tài khoản.</summary>
public class SsoTests
{
    private static SsoProviderInput In(string kind = "oidc", string? tenant = null, string? authority = "https://id.congty.vn", string? domains = "congty.vn",
        string? match = "email", bool enabled = true, string? clientId = "app-1")
        => new(kind, null, tenant, authority, clientId, null, null, domains, match, enabled, 0);

    [Fact]
    public void Validates_provider_settings()
    {
        Assert.Null(SsoRules.Validate(In(), hasSecret: true));
        Assert.Contains("Client secret", SsoRules.Validate(In(), hasSecret: false));
        Assert.Null(SsoRules.Validate(In(enabled: false), hasSecret: false));                 // tắt: chưa cần secret
        Assert.Contains("Loại nhà cung cấp", SsoRules.Validate(In(kind: "saml"), true));
        Assert.Contains("Client ID", SsoRules.Validate(In(clientId: " "), true));
        Assert.Contains("Cách khớp", SsoRules.Validate(In(match: "phone"), true));
        Assert.Contains("Authority", SsoRules.Validate(In(authority: "http://id.congty.vn"), true));
        Assert.Contains("Authority", SsoRules.Validate(In(authority: "https://id.congty.vn/?a=1"), true));
        Assert.Contains("Authority", SsoRules.Validate(In(authority: "id.congty.vn"), true));
        Assert.Null(SsoRules.Validate(In(authority: "http://127.0.0.1:3901"), true));          // thử nghiệm trên chính máy
        Assert.Contains("tenant chung", SsoRules.Validate(In("microsoft", "organizations", null), true));
        Assert.Contains("Tenant ID", SsoRules.Validate(In("microsoft", "", null), true));
        Assert.Contains("Tenant ID không hợp lệ", SsoRules.Validate(In("microsoft", "a/b", null), true));
        Assert.Null(SsoRules.Validate(In("microsoft", "congty.onmicrosoft.com", null), true));
        Assert.Contains("Google", SsoRules.Validate(In("google", null, null, domains: null), true));
        Assert.Null(SsoRules.Validate(In("google", null, null, domains: "congty.vn"), true));
        Assert.Contains("không hợp lệ", SsoRules.Validate(In(domains: "congty"), true));
    }

    [Fact]
    public void Normalizes_domains_and_scopes()
    {
        Assert.Equal("congty.vn,abc.com", SsoRules.NormalizeDomains(" @CongTy.vn; abc.com,congty.vn\n"));
        Assert.Null(SsoRules.NormalizeDomains(" , "));
        Assert.Equal("openid email profile", SsoRules.ScopesOf(null));
        Assert.Equal("openid email", SsoRules.ScopesOf("email"));
        Assert.Equal("email openid offline_access", SsoRules.ScopesOf(" email  openid offline_access"));
    }

    [Fact]
    public void Builds_authority_by_kind()
    {
        Assert.Equal("https://login.microsoftonline.com/congty.onmicrosoft.com/v2.0", SsoRules.Authority(new SsoProvider { Kind = "microsoft", Tenant = "congty.onmicrosoft.com" }));
        Assert.Equal("https://accounts.google.com", SsoRules.Authority(new SsoProvider { Kind = "google" }));
        Assert.Equal("https://id.congty.vn/realms/x", SsoRules.Authority(new SsoProvider { Kind = "oidc", Authority = "https://id.congty.vn/realms/x/" }));
        Assert.True(SsoRules.IsLoopbackHttp("http://localhost:8080"));
        Assert.False(SsoRules.IsLoopbackHttp("https://localhost"));
        Assert.False(SsoRules.IsLoopbackHttp("http://10.0.0.1"));
    }

    private static Func<string, string?> Claims(params (string K, string V)[] c) => k => c.FirstOrDefault(x => x.K == k).V;

    [Fact]
    public void Reads_identity_from_claims()
    {
        var oidc = new SsoProvider { Kind = "oidc", AllowedDomains = "congty.vn" };
        var (id, err) = SsoRules.IdentityFrom(oidc, Claims(("sub", "s1"), ("email", " A.B@CongTy.vn ")));
        Assert.Null(err);
        Assert.Equal(new SsoIdentity("s1", "a.b@congty.vn"), id);
        Assert.Contains("sub", SsoRules.IdentityFrom(oidc, Claims(("email", "a@congty.vn"))).Error);
        Assert.Contains("@khac.vn", SsoRules.IdentityFrom(oidc, Claims(("sub", "s"), ("email", "a@khac.vn"))).Error);
        Assert.Contains("email", SsoRules.IdentityFrom(oidc, Claims(("sub", "s"), ("email", "a@congty.vn"), ("email_verified", "false"))).Error);
        Assert.Contains("email", SsoRules.IdentityFrom(oidc, Claims(("sub", "s"), ("email", "@congty.vn"))).Error);

        // Google: bắt buộc email_verified.
        var google = new SsoProvider { Kind = "google", AllowedDomains = "congty.vn" };
        Assert.NotNull(SsoRules.IdentityFrom(google, Claims(("sub", "g"), ("email", "a@congty.vn"))).Error);
        Assert.Null(SsoRules.IdentityFrom(google, Claims(("sub", "g"), ("email", "a@congty.vn"), ("email_verified", "true"))).Error);

        // Microsoft: không có email → preferred_username; tenant GUID phải khớp tid.
        var tid = Guid.NewGuid();
        var ms = new SsoProvider { Kind = "microsoft", Tenant = tid.ToString() };
        var r = SsoRules.IdentityFrom(ms, Claims(("sub", "m"), ("tid", tid.ToString().ToUpperInvariant()), ("preferred_username", "Nv@CongTy.vn")));
        Assert.Equal("nv@congty.vn", r.Identity!.Email);
        Assert.Contains("tenant", SsoRules.IdentityFrom(ms, Claims(("sub", "m"), ("tid", Guid.NewGuid().ToString()), ("email", "a@congty.vn"))).Error);
        Assert.Null(SsoRules.IdentityFrom(new SsoProvider { Kind = "microsoft", Tenant = "congty.onmicrosoft.com" },
            Claims(("sub", "m"), ("upn", "x@congty.vn"))).Error);
    }

    [Theory]
    [InlineData("email", "email", "nv.a@congty.vn")]
    [InlineData("username", "username", "nv.a@congty.vn")]
    [InlineData("username-local", "username", "nv.a")]
    public void Matches_erp_account(string matchBy, string column, string value)
        => Assert.Equal((column, value), SsoRules.MatchOf(matchBy, "nv.a@congty.vn"));
}
