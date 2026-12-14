namespace ScarletSails.Erp.Api.Domain;

/// <summary>Nhà cung cấp SSO OpenID Connect (190).</summary>
public sealed class SsoProvider
{
    public const string Columns = "id, kind, name, tenant, authority, client_id, client_secret_enc, scopes, allowed_domains, match_by, enabled, sort_order, " +
                                  "updated_at, last_login_at, end_session, saml_idp_entity_id, saml_sso_url, saml_cert_pem, saml_email_attr, saml_sp_entity_id";
    public int Id { get; set; }
    public string Kind { get; set; } = "oidc";
    public string Name { get; set; } = "";
    public string? Tenant { get; set; }
    public string? Authority { get; set; }
    public string ClientId { get; set; } = "";
    public string? ClientSecretEnc { get; set; }
    public string? Scopes { get; set; }
    public string? AllowedDomains { get; set; }
    public string MatchBy { get; set; } = "email";
    public bool Enabled { get; set; }
    public int SortOrder { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public DateTime? LastLoginAt { get; set; }
    public bool EndSession { get; set; }
    // SAML 2.0 (217)
    public string? SamlIdpEntityId { get; set; }
    public string? SamlSsoUrl { get; set; }
    public string? SamlCertPem { get; set; }
    public string? SamlEmailAttr { get; set; }
    public string? SamlSpEntityId { get; set; }
}

public sealed record SsoProviderInput(string? Kind, string? Name, string? Tenant, string? Authority, string? ClientId, string? ClientSecret, string? Scopes,
    string? AllowedDomains, string? MatchBy, bool Enabled, int SortOrder, bool EndSession = false,
    string? SamlIdpEntityId = null, string? SamlSsoUrl = null, string? SamlCertPem = null, string? SamlEmailAttr = null, string? SamlSpEntityId = null);

/// <summary>Danh tính nhà cung cấp trả về (đã kiểm chữ ký id_token).</summary>
public sealed record SsoIdentity(string Subject, string Email);

public static class SsoRules
{
    public static readonly Dictionary<string, string> KindLabels = new()
    {
        ["microsoft"] = "Microsoft Entra ID (Microsoft 365)",
        ["google"] = "Google Workspace",
        ["oidc"] = "Nhà cung cấp OpenID Connect khác",
        ["saml"] = "SAML 2.0 (ADFS, Entra ID, Okta, Google, Keycloak…)",
    };

    public static readonly Dictionary<string, string> MatchLabels = new()
    {
        ["email"] = "Email tài khoản ERP = email đăng nhập SSO",
        ["username"] = "Tên đăng nhập ERP = email đăng nhập SSO",
        ["username-local"] = "Tên đăng nhập ERP = phần trước @ của email",
    };

    public const string DefaultScopes = "openid email profile";
    public static readonly string[] SharedTenants = ["common", "organizations", "consumers"];

    public static string DefaultName(string kind) => kind switch { "microsoft" => "Microsoft 365", "google" => "Google", "saml" => "Tài khoản công ty", _ => "SSO" };

    /// <summary>Tên miền email: tách theo phẩy / chấm phẩy / khoảng trắng, bỏ @ đầu, chữ thường, không trùng. Rỗng → null (mọi tên miền).</summary>
    public static string? NormalizeDomains(string? s)
    {
        var parts = (s ?? "").Split([',', ';', ' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(x => x.TrimStart('@').ToLowerInvariant()).Where(x => x.Length > 0).Distinct().ToArray();
        return parts.Length == 0 ? null : string.Join(",", parts);
    }

    /// <summary>http:// chỉ nhận cho nhà cung cấp chạy trên chính máy (thử nghiệm); địa chỉ khác bắt buộc https.</summary>
    public static bool IsLoopbackHttp(string? url)
        => Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttp && u.IsLoopback;

    public static string Authority(SsoProvider p) => p.Kind switch
    {
        "microsoft" => $"https://login.microsoftonline.com/{Uri.EscapeDataString(p.Tenant ?? "")}/v2.0",
        "google" => "https://accounts.google.com",
        _ => (p.Authority ?? "").TrimEnd('/'),
    };

    /// <summary>Scope gửi đi: luôn có openid.</summary>
    public static string ScopesOf(string? scopes)
    {
        var s = string.IsNullOrWhiteSpace(scopes) ? DefaultScopes : string.Join(' ', scopes.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return s.Split(' ').Contains("openid") ? s : "openid " + s;
    }

    /// <summary>Kiểm nhập cấu hình. <paramref name="hasSecret"/>: sau khi lưu có client secret.</summary>
    public static string? Validate(SsoProviderInput i, bool hasSecret)
    {
        var kind = (i.Kind ?? "").Trim().ToLowerInvariant();
        if (!KindLabels.ContainsKey(kind)) return "Loại nhà cung cấp không hợp lệ.";
        if (!string.IsNullOrWhiteSpace(i.MatchBy) && !MatchLabels.ContainsKey(i.MatchBy.Trim().ToLowerInvariant())) return "Cách khớp tài khoản không hợp lệ.";
        if ((i.Name?.Trim().Length ?? 0) > 100) return "Tên nút đăng nhập tối đa 100 ký tự.";
        if (kind == "saml")
            return SamlRules.ValidateConfig(i.SamlIdpEntityId, i.SamlSsoUrl, i.SamlCertPem, i.SamlSpEntityId, i.SamlEmailAttr) ?? ValidateDomains(i);
        if (string.IsNullOrWhiteSpace(i.ClientId)) return "Nhập Client ID (Application ID).";
        if (i.ClientId.Trim().Length > 300) return "Client ID quá dài.";
        if (kind == "microsoft")
        {
            var t = i.Tenant?.Trim() ?? "";
            if (t.Length == 0) return "Nhập Tenant ID (hoặc tên miền tenant, vd congty.onmicrosoft.com).";
            if (SharedTenants.Contains(t.ToLowerInvariant()))
                return "Không dùng tenant chung (common / organizations / consumers) — nhập Tenant ID của công ty để chỉ nhận tài khoản công ty.";
            if (t.Length > 200 || t.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '-' or '.'))) return "Tenant ID không hợp lệ.";
        }
        if (kind == "oidc")
        {
            var a = i.Authority?.Trim().TrimEnd('/') ?? "";
            if (!Uri.TryCreate(a, UriKind.Absolute, out var u) || !(u.Scheme == Uri.UriSchemeHttps || IsLoopbackHttp(a)) || u.Query.Length > 0 || a.Length > 400)
                return "Nhập Authority dạng https://… (địa chỉ có /.well-known/openid-configuration).";
        }
        if ((i.Scopes?.Length ?? 0) > 300) return "Scope tối đa 300 ký tự.";
        if (ValidateDomains(i) is { } de) return de;
        if (kind == "google" && i.Enabled && NormalizeDomains(i.AllowedDomains) is null)
            return "Google: nhập tên miền công ty được phép (vd congty.vn) — không thì mọi tài khoản Gmail khớp email đều đăng nhập được.";
        if (i.Enabled && !hasSecret) return "Bật đăng nhập cần Client secret.";
        return null;
    }

    private static string? ValidateDomains(SsoProviderInput i)
    {
        if ((NormalizeDomains(i.AllowedDomains)?.Length ?? 0) > 500) return "Danh sách tên miền tối đa 500 ký tự.";
        if (NormalizeDomains(i.AllowedDomains)?.Split(',').FirstOrDefault(d => !d.Contains('.') || d.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '-' or '.'))) is { } bad)
            return $"Tên miền \"{bad}\" không hợp lệ.";
        return null;
    }

    /// <summary>Email hợp lệ + thuộc tên miền được phép (dùng chung OIDC / SAML). Trả lỗi hoặc null.</summary>
    public static string? CheckEmail(SsoProvider p, string? email)
    {
        if (string.IsNullOrWhiteSpace(email) || email.IndexOf('@') is <= 0 || email.EndsWith('@'))
            return "Nhà cung cấp không trả email (đã xác minh) của tài khoản.";
        var domain = email[(email.IndexOf('@') + 1)..];
        if (NormalizeDomains(p.AllowedDomains) is { } allowed && !allowed.Split(',').Contains(domain))
            return $"Tên miền @{domain} không được phép đăng nhập.";
        return null;
    }

    /// <summary>
    /// Danh tính từ assertion SAML đã kiểm chữ ký: NameID ổn định (persistent / email / unspecified) làm mã liên kết; NameID tạm thời (transient)
    /// đổi mỗi lần nên liên kết theo email.
    /// </summary>
    public static (SsoIdentity? Identity, string? Error) IdentityFrom(SsoProvider p, SamlAssertion a)
    {
        if (CheckEmail(p, a.Email) is { } err)
            return (null, a.Email is null ? "IdP không gửi email của tài khoản — trả NameID dạng email hoặc thêm thuộc tính email (khai tên thuộc tính trong cấu hình)." : err);
        var sub = a.NameIdFormat == SamlRules.NameIdTransient ? "email:" + a.Email : a.NameId;
        return (new SsoIdentity(sub.Length > 255 ? sub[..255] : sub, a.Email!), null);
    }

    /// <summary>
    /// Lấy danh tính từ claim của id_token đã kiểm chữ ký: sub + email (chữ thường).
    /// Google: email phải email_verified. Microsoft: không có email thì lấy preferred_username / upn; tenant là GUID thì tid phải khớp.
    /// OIDC khác: email_verified = false thì không nhận. Tên miền ngoài danh sách được phép → lỗi.
    /// </summary>
    public static (SsoIdentity? Identity, string? Error) IdentityFrom(SsoProvider p, Func<string, string?> claim)
    {
        var sub = claim("sub");
        if (string.IsNullOrWhiteSpace(sub)) return (null, "Nhà cung cấp không trả mã định danh tài khoản (sub).");
        if (p.Kind == "microsoft" && Guid.TryParse(p.Tenant, out var tid) && !string.Equals(claim("tid"), tid.ToString(), StringComparison.OrdinalIgnoreCase))
            return (null, "Tài khoản không thuộc tenant Microsoft của công ty.");
        var verified = claim("email_verified");
        var email = claim("email");
        if (p.Kind == "google" && !string.Equals(verified, "true", StringComparison.OrdinalIgnoreCase)) email = null;
        if (p.Kind == "oidc" && string.Equals(verified, "false", StringComparison.OrdinalIgnoreCase)) email = null;
        if (string.IsNullOrWhiteSpace(email) && p.Kind == "microsoft") email = claim("preferred_username") ?? claim("upn");
        email = email?.Trim().ToLowerInvariant();
        if (CheckEmail(p, email) is { } err) return (null, err);
        // Microsoft: oid ổn định trong tenant (sub khác nhau theo ứng dụng nhưng vẫn ổn định cho ứng dụng này) — dùng sub cho mọi loại.
        return (new SsoIdentity(sub.Trim(), email), null);
    }

    /// <summary>Cột + giá trị khớp tài khoản ERP (so chữ thường).</summary>
    public static (string Column, string Value) MatchOf(string matchBy, string email) => matchBy switch
    {
        "username" => ("username", email),
        "username-local" => ("username", email[..email.IndexOf('@')]),
        _ => ("email", email),
    };
}
