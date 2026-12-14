using System.Collections.Concurrent;
using System.Data;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using Dapper;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record SsoCompleteInput(string? Ticket);
public sealed record SsoOptionsInput(bool SsoOnly, bool SsoOnlyAdmins);
public sealed record SamlMetadataInput(string? Xml);

/// <summary>
/// Đăng nhập một lần (SSO) bằng OpenID Connect (190). Luồng authorization code + PKCE: máy chủ đổi mã lấy id_token bằng client secret,
/// kiểm chữ ký id_token theo JWKS của nhà cung cấp + issuer / audience / hạn / nonce. state = dữ liệu mã hoá Data Protection (hạn 10 phút) kèm băm của
/// cookie gắn trình duyệt (chống CSRF / đăng nhập hộ). Chỉ khớp tài khoản ERP có sẵn; lần đầu gắn sub của nhà cung cấp với tài khoản (sso_links).
/// Kết quả chuyển sang trang web bằng mã dùng một lần (sso_tickets, 2 phút, cùng IP) — token phiên không nằm trên địa chỉ trang.
/// </summary>
public sealed class SsoService(IDataProtectionProvider dp, IConfiguration config, ILogger<SsoService> log)
{
    private readonly IDataProtector _secret = dp.CreateProtector("ScarletSails.Erp.Sso.ClientSecret.v1");
    private readonly ITimeLimitedDataProtector _state = dp.CreateProtector("ScarletSails.Erp.Sso.State.v1").ToTimeLimitedDataProtector();
    private readonly ConcurrentDictionary<string, ConfigurationManager<OpenIdConnectConfiguration>> _discovery = new();
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };
    public const string BindingCookie = "erp_sso";
    public const string CookiePath = "/api/auth/sso";
    public static readonly TimeSpan StateLife = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan TicketLife = TimeSpan.FromMinutes(2);

    public string Protect(string plain) => _secret.Protect(plain);

    public static async Task<SsoProvider?> ProviderAsync(IDbConnection conn, int id)
        => await conn.QuerySingleOrDefaultAsync<SsoProvider>($"select {SsoProvider.Columns} from sso_providers where id = @id", new { id });

    /// <summary>Địa chỉ gốc công khai của trang (App:PublicBaseUrl, không có thì theo yêu cầu — sau proxy lấy X-Forwarded-Proto).</summary>
    public string PublicBase(HttpContext ctx)
    {
        var configured = config["App:PublicBaseUrl"];
        return (string.IsNullOrWhiteSpace(configured) ? $"{ctx.Request.Scheme}://{ctx.Request.Host}" : configured).TrimEnd('/');
    }

    public string RedirectUri(HttpContext ctx) => PublicBase(ctx) + CookiePath + "/callback";

    // ---------------- SAML 2.0 (217) ----------------
    public const string SamlCookie = "erp_saml";
    /// <summary>Assertion Consumer Service — IdP gửi phản hồi (HTTP-POST) về đây.</summary>
    public string AcsUrl(HttpContext ctx) => PublicBase(ctx) + CookiePath + "/saml/acs";
    public string SpMetadataUrl(HttpContext ctx, int providerId) => PublicBase(ctx) + CookiePath + $"/saml/{providerId}/metadata";
    /// <summary>Entity ID của phần mềm: khai riêng, không có thì là địa chỉ metadata.</summary>
    public string SpEntityId(HttpContext ctx, SsoProvider p) => string.IsNullOrWhiteSpace(p.SamlSpEntityId) ? SpMetadataUrl(ctx, p.Id) : p.SamlSpEntityId.Trim();

    /// <summary>Bắt đầu SAML: lưu yêu cầu (ID dùng một lần), trả địa chỉ IdP + giá trị cookie gắn trình duyệt (chỉ khi https — cookie SameSite=None cần Secure).</summary>
    public async Task<(string Url, string? Binding)> SamlStartAsync(IDbConnection conn, HttpContext ctx, SsoProvider p)
    {
        var id = SamlRules.NewRequestId();
        var binding = ctx.Request.IsHttps ? Rand(24) : null;
        await conn.ExecuteAsync("""
            delete from saml_requests where expires_at < now() - interval '1 day';
            insert into saml_requests(id, provider_id, binding_hash, ip, expires_at) values (@id, @pid, @bh, @ip, @exp)
            """, new { id, pid = p.Id, bh = binding is null ? null : Sha(binding), ip = ctx.Connection.RemoteIpAddress?.ToString(), exp = DateTime.UtcNow + SamlRules.RequestLife });
        var xml = SamlRules.AuthnRequestXml(id, DateTime.UtcNow, p.SamlSsoUrl!, AcsUrl(ctx), SpEntityId(ctx, p));
        return (SamlRules.RedirectUrl(p.SamlSsoUrl!, xml, id), binding);
    }

    /// <summary>Trang nhận phản hồi SAML: dùng yêu cầu (một lần) → nhà cung cấp → kiểm phản hồi → danh tính.</summary>
    public async Task<CallbackResult> SamlAcsAsync(IDbConnection conn, HttpContext ctx, string? samlResponse, string? relayState, string? bindingCookie)
    {
        if (string.IsNullOrWhiteSpace(relayState) || relayState.Length > 64)
            return new("Đăng nhập SAML phải bắt đầu từ nút trên trang đăng nhập của phần mềm (không nhận đăng nhập do IdP tự gửi tới).");
        var req = await conn.QuerySingleOrDefaultAsync<(int ProviderId, string? BindingHash)>("""
            update saml_requests set used_at = now() where id = @relayState and used_at is null and expires_at > now() returning provider_id, binding_hash
            """, new { relayState });
        if (req == default) return new("Phiên đăng nhập SAML đã hết hạn hoặc đã dùng. Hãy bấm đăng nhập lại từ trang đăng nhập.");
        if (req.BindingHash is not null && (string.IsNullOrEmpty(bindingCookie)
            || !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Sha(bindingCookie)), Encoding.ASCII.GetBytes(req.BindingHash))))
            return new("Phiên đăng nhập SAML không khớp trình duyệt. Hãy bấm đăng nhập lại từ trang đăng nhập.");
        var p = await ProviderAsync(conn, req.ProviderId);
        if (p is null || !p.Enabled || p.Kind != "saml") return new("Nhà cung cấp đăng nhập đang tắt.");
        var certs = SamlRules.ParseCerts(p.SamlCertPem, out _);
        if (certs is null) return new("Chứng chỉ IdP đã lưu không đọc được — quản trị nhập lại.", p);
        var (a, err) = SamlRules.Validate(samlResponse, new SamlConfig(p.SamlIdpEntityId!, SpEntityId(ctx, p), AcsUrl(ctx), p.SamlEmailAttr),
            certs, relayState, DateTime.UtcNow);
        if (err is not null)
        {
            log.LogWarning("SAML {Provider}: phản hồi bị từ chối — {Error}", p.Name, err);
            return new(err, p);
        }
        var (identity, idErr) = SsoRules.IdentityFrom(p, a!);
        return idErr is null ? new(null, p, identity) : new(idErr, p);
    }

    /// <summary>Bộ đọc cấu hình OpenID (cache theo nhà cung cấp + authority; tự làm mới khoá theo chu kỳ của thư viện).</summary>
    public ConfigurationManager<OpenIdConnectConfiguration> ManagerOf(SsoProvider p)
    {
        var authority = SsoRules.Authority(p);
        return _discovery.GetOrAdd($"{p.Id}|{authority}", _ => new ConfigurationManager<OpenIdConnectConfiguration>(
            authority + "/.well-known/openid-configuration", new OpenIdConnectConfigurationRetriever(),
            new HttpDocumentRetriever(Http) { RequireHttps = !SsoRules.IsLoopbackHttp(authority) }));
    }

    public void Forget(int id)
    {
        foreach (var k in _discovery.Keys.Where(k => k.StartsWith(id + "|"))) _discovery.TryRemove(k, out _);
    }

    /// <summary>Trang quay về sau khi đăng xuất khỏi nhà cung cấp (quản trị khai báo ở nhà cung cấp: "post logout redirect URI").</summary>
    public string PostLogoutUri(HttpContext ctx) => PublicBase(ctx) + "/";

    /// <summary>Địa chỉ đăng xuất khỏi nhà cung cấp (OpenID RP-Initiated Logout: client_id + post_logout_redirect_uri). Nhà cung cấp không có
    /// end_session_endpoint (vd Google) / không đọc được cấu hình → null (chỉ đăng xuất ERP).</summary>
    public async Task<string?> EndSessionUrlAsync(SsoProvider p, string postLogout)
    {
        try
        {
            var cfg = await ManagerOf(p).GetConfigurationAsync(CancellationToken.None);
            if (string.IsNullOrWhiteSpace(cfg.EndSessionEndpoint)) return null;
            var q = $"client_id={Uri.EscapeDataString(p.ClientId)}&post_logout_redirect_uri={Uri.EscapeDataString(postLogout)}";
            return cfg.EndSessionEndpoint + (cfg.EndSessionEndpoint.Contains('?') ? "&" : "?") + q;
        }
        catch (Exception e)
        {
            log.LogWarning(e, "SSO {Provider}: không đọc được địa chỉ đăng xuất.", p.Name);
            return null;
        }
    }

    private sealed record StatePayload(int P, string N, string V, string B, string R);

    /// <summary>Địa chỉ chuyển sang nhà cung cấp + giá trị cookie gắn trình duyệt.</summary>
    public async Task<(string? Error, string? Url, string? Binding)> StartAsync(SsoProvider p, string redirectUri)
    {
        OpenIdConnectConfiguration cfg;
        try { cfg = await ManagerOf(p).GetConfigurationAsync(CancellationToken.None); }
        catch (Exception e)
        {
            log.LogWarning(e, "SSO {Provider}: không đọc được cấu hình OpenID.", p.Name);
            return ("Không kết nối được nhà cung cấp đăng nhập — liên hệ quản trị hệ thống.", null, null);
        }
        var nonce = Rand(24);
        var verifier = Rand(48);
        var binding = Rand(24);
        var state = _state.Protect(JsonSerializer.Serialize(new StatePayload(p.Id, nonce, verifier, Sha(binding), redirectUri)), StateLife);
        var q = new Dictionary<string, string>
        {
            ["client_id"] = p.ClientId, ["response_type"] = "code", ["redirect_uri"] = redirectUri, ["scope"] = SsoRules.ScopesOf(p.Scopes),
            ["state"] = state, ["nonce"] = nonce, ["code_challenge"] = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))),
            ["code_challenge_method"] = "S256", ["prompt"] = "select_account",
        };
        // Google: gợi ý chỉ hiện tài khoản của tên miền công ty (vẫn kiểm lại khi nhận id_token).
        if (p.Kind == "google" && SsoRules.NormalizeDomains(p.AllowedDomains) is { } d && !d.Contains(',')) q["hd"] = d;
        var url = cfg.AuthorizationEndpoint + (cfg.AuthorizationEndpoint.Contains('?') ? "&" : "?")
                  + string.Join("&", q.Select(kv => Uri.EscapeDataString(kv.Key) + "=" + Uri.EscapeDataString(kv.Value)));
        return (null, url, binding);
    }

    /// <summary>Kết quả trang quay về: nhà cung cấp + danh tính, hoặc lỗi (câu báo cho người dùng).</summary>
    public sealed record CallbackResult(string? Error, SsoProvider? Provider = null, SsoIdentity? Identity = null);

    public async Task<CallbackResult> CallbackAsync(IDbConnection conn, string? code, string? state, string? bindingCookie)
    {
        if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(state)) return new("Thiếu mã đăng nhập từ nhà cung cấp.");
        StatePayload st;
        try { st = JsonSerializer.Deserialize<StatePayload>(_state.Unprotect(state))!; }
        catch (Exception) { return new("Phiên đăng nhập SSO đã hết hạn hoặc không hợp lệ. Hãy thử lại."); }
        if (string.IsNullOrEmpty(bindingCookie)
            || !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Sha(bindingCookie)), Encoding.ASCII.GetBytes(st.B)))
            return new("Phiên đăng nhập SSO không khớp trình duyệt. Hãy bấm đăng nhập lại từ trang đăng nhập.");
        var p = await ProviderAsync(conn, st.P);
        if (p is null || !p.Enabled || string.IsNullOrEmpty(p.ClientSecretEnc)) return new("Nhà cung cấp đăng nhập đang tắt.");
        string secret;
        try { secret = _secret.Unprotect(p.ClientSecretEnc); }
        catch (CryptographicException) { return new("Client secret đã lưu không giải mã được — quản trị nhập lại.", p); }

        OpenIdConnectConfiguration cfg;
        try { cfg = await ManagerOf(p).GetConfigurationAsync(CancellationToken.None); }
        catch (Exception e)
        {
            log.LogWarning(e, "SSO {Provider}: không đọc được cấu hình OpenID.", p.Name);
            return new("Không kết nối được nhà cung cấp đăng nhập.", p);
        }

        // Đổi mã lấy token (máy chủ ↔ máy chủ, client secret + PKCE).
        string idToken;
        try
        {
            using var resp = await Http.PostAsync(cfg.TokenEndpoint, new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "authorization_code", ["code"] = code, ["redirect_uri"] = st.R, ["client_id"] = p.ClientId,
                ["client_secret"] = secret, ["code_verifier"] = st.V,
            }));
            var body = await resp.Content.ReadAsStringAsync();
            if (!resp.IsSuccessStatusCode)
            {
                log.LogWarning("SSO {Provider}: đổi mã thất bại {Status} {Body}", p.Name, (int)resp.StatusCode, body.Length > 400 ? body[..400] : body);
                return new("Nhà cung cấp từ chối đăng nhập (kiểm tra Client secret / Redirect URI).", p);
            }
            using var doc = JsonDocument.Parse(body);
            if (!doc.RootElement.TryGetProperty("id_token", out var el) || el.ValueKind != JsonValueKind.String || el.GetString() is not { Length: > 0 } t)
                return new("Nhà cung cấp không trả id_token.", p);
            idToken = t;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException)
        {
            log.LogWarning(e, "SSO {Provider}: lỗi khi đổi mã.", p.Name);
            return new("Không đổi được mã đăng nhập với nhà cung cấp.", p);
        }

        var tvp = new TokenValidationParameters
        {
            ValidIssuer = cfg.Issuer, ValidateIssuer = true, ValidAudience = p.ClientId, ValidateAudience = true,
            IssuerSigningKeys = cfg.SigningKeys, ValidateIssuerSigningKey = true, ValidateLifetime = true, RequireExpirationTime = true,
            RequireSignedTokens = true, ClockSkew = TimeSpan.FromMinutes(2),
        };
        if (p.Kind == "google") tvp.ValidIssuers = ["https://accounts.google.com", "accounts.google.com"];
        var handler = new JsonWebTokenHandler();
        var result = await handler.ValidateTokenAsync(idToken, tvp);
        if (!result.IsValid && result.Exception is SecurityTokenSignatureKeyNotFoundException)
        {
            // Khoá vừa xoay vòng: làm mới cấu hình một lần rồi kiểm lại.
            ManagerOf(p).RequestRefresh();
            cfg = await ManagerOf(p).GetConfigurationAsync(CancellationToken.None);
            tvp.IssuerSigningKeys = cfg.SigningKeys;
            result = await handler.ValidateTokenAsync(idToken, tvp);
        }
        if (!result.IsValid)
        {
            log.LogWarning(result.Exception, "SSO {Provider}: id_token không hợp lệ.", p.Name);
            return new("Không xác thực được thông tin đăng nhập từ nhà cung cấp.", p);
        }
        string? Claim(string k) => result.Claims.TryGetValue(k, out var v) ? v switch { null => null, bool b => b ? "true" : "false", _ => v.ToString() } : null;
        if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(Claim("nonce") ?? ""), Encoding.UTF8.GetBytes(st.N)))
            return new("Phiên đăng nhập SSO không hợp lệ (nonce).", p);
        var (identity, error) = SsoRules.IdentityFrom(p, Claim);
        return error is null ? new(null, p, identity) : new(error, p);
    }

    /// <summary>
    /// Tài khoản ERP của danh tính: đã gắn sub → tài khoản đó; chưa → khớp đúng một tài khoản theo cấu hình rồi gắn (tài khoản đã gắn danh tính khác → từ chối).
    /// </summary>
    public static async Task<(int? UserId, string? Error)> ResolveUserAsync(IDbConnection conn, SsoProvider p, SsoIdentity id)
    {
        var linked = await conn.QuerySingleOrDefaultAsync<int?>("select user_id from sso_links where provider_id = @pid and subject = @sub",
            new { pid = p.Id, sub = id.Subject });
        if (linked is int u)
        {
            await conn.ExecuteAsync("update sso_links set email = @email where provider_id = @pid and subject = @sub", new { email = id.Email, pid = p.Id, sub = id.Subject });
            return (u, null);
        }
        var (col, value) = SsoRules.MatchOf(p.MatchBy, id.Email);
        var ids = (await conn.QueryAsync<int>($"select id from users where lower({col}) = @value limit 2", new { value })).ToList();
        if (ids.Count == 0) return (null, $"Không có tài khoản phần mềm nào khớp {id.Email}. Liên hệ quản trị hệ thống để được cấp tài khoản.");
        if (ids.Count > 1) return (null, $"Có nhiều tài khoản phần mềm cùng khớp {id.Email} — liên hệ quản trị hệ thống.");
        var other = await conn.QuerySingleOrDefaultAsync<string>("select email from sso_links where provider_id = @pid and user_id = @uid",
            new { pid = p.Id, uid = ids[0] });
        if (other is not null)
            return (null, $"Tài khoản phần mềm khớp {id.Email} đã gắn với một tài khoản {p.Name} khác — liên hệ quản trị hệ thống để gỡ gắn.");
        await conn.ExecuteAsync("insert into sso_links(provider_id, subject, user_id, email) values (@pid, @sub, @uid, @email) on conflict do nothing",
            new { pid = p.Id, sub = id.Subject, uid = ids[0], email = id.Email });
        return (ids[0], null);
    }

    /// <summary>Tạo mã dùng một lần (lưu băm) cho trang web đổi lấy phiên / câu báo lỗi.</summary>
    public static async Task<string> TicketAsync(IDbConnection conn, int? providerId, int? userId, string? error, string ip)
    {
        await conn.ExecuteAsync("delete from sso_tickets where expires_at < now() - interval '1 day'");
        var token = Rand(32);
        await conn.ExecuteAsync("""
            insert into sso_tickets(token_hash, provider_id, user_id, error, expires_at, ip) values (@h, @providerId, @userId, @error, @exp, @ip)
            """, new { h = Sha(token), providerId, userId, error = error is { Length: > 500 } ? error[..500] : error, exp = DateTime.UtcNow + TicketLife, ip });
        return token;
    }

    public static string Rand(int bytes) => Base64Url(RandomNumberGenerator.GetBytes(bytes));
    public static string Base64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    public static string Sha(string s) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s))).ToLowerInvariant();
}

public static class SsoEndpoints
{
    private static async Task LogFailureAsync(IDbConnection conn, HttpContext ctx, string username, int? userId, string reason, string detail)
    {
        var ip = ctx.Connection.RemoteIpAddress?.ToString() ?? "?";
        var ua = ctx.Request.Headers.UserAgent.ToString() is { Length: > 0 } a ? a[..Math.Min(a.Length, 400)] : null;
        username = username.Length > 100 ? username[..100] : username;
        await conn.ExecuteAsync("insert into login_failures(username, user_id, reason, ip, user_agent) values (@username, @userId, @reason, @ip, @ua)",
            new { username, userId, reason, ip, ua });
        await Audit.WriteAsync(conn, null, null, userId, reason is "disabled" or "sso_unlinked" ? "login_blocked" : "login_failed", "auth", null,
            $"{username} — {ip} — {reason}: {detail}");
    }

    /// <summary>Sau khi nhà cung cấp trả về (OIDC / SAML): khớp tài khoản, ghi đăng nhập sai nếu lỗi, tạo mã dùng một lần cho trang web.</summary>
    private static async Task<string> FinishAsync(IDbConnection conn, HttpContext ctx, SsoService.CallbackResult r, string ip, bool logCancel)
    {
        int? userId = null;
        var reason = "sso_error";
        var msg = r.Error;
        if (msg is null)
        {
            (userId, msg) = await SsoService.ResolveUserAsync(conn, r.Provider!, r.Identity!);
            if (msg is not null) reason = "sso_unlinked";
        }
        if (msg is not null)
        {
            if (logCancel)
                await LogFailureAsync(conn, ctx, r.Identity?.Email ?? "(sso)", null, reason, (r.Provider?.Name is { } n ? n + ": " : "") + msg);
            userId = null;
        }
        return await SsoService.TicketAsync(conn, r.Provider?.Id, userId, msg, ip);
    }

    /// <summary>Đăng nhập (không cần phiên): danh sách nút, bắt đầu, trang quay về, đổi mã lấy phiên.</summary>
    public static void MapPublic(RouteGroupBuilder api)
    {
        api.MapGet("/auth/sso/providers", async (Db db) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("select id, kind, name from sso_providers where enabled order by sort_order, name"));
        });

        api.MapGet("/auth/sso/{id:int}/start", async (HttpContext ctx, Db db, SsoService sso, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var ip = ctx.Connection.RemoteIpAddress?.ToString() ?? "?";
            var p = await SsoService.ProviderAsync(conn, id);
            string? error = p is null || !p.Enabled ? "Nhà cung cấp đăng nhập không tồn tại hoặc đang tắt." : null;
            if (error is null && p!.Kind == "saml")
            {
                var (samlUrl, samlBinding) = await sso.SamlStartAsync(conn, ctx, p);
                if (samlBinding is not null)
                    ctx.Response.Cookies.Append(SsoService.SamlCookie, samlBinding, new CookieOptions
                    {
                        // IdP gửi phản hồi bằng POST từ trang khác: cookie phải SameSite=None (bắt buộc Secure — chỉ khi chạy https).
                        HttpOnly = true, Secure = true, SameSite = SameSiteMode.None, Path = SsoService.CookiePath, MaxAge = SamlRules.RequestLife,
                    });
                return Results.Redirect(samlUrl);
            }
            if (error is null)
            {
                var (err, url, binding) = await sso.StartAsync(p!, sso.RedirectUri(ctx));
                if (err is null)
                {
                    ctx.Response.Cookies.Append(SsoService.BindingCookie, binding!, new CookieOptions
                    {
                        HttpOnly = true, Secure = ctx.Request.IsHttps, SameSite = SameSiteMode.Lax, Path = SsoService.CookiePath, MaxAge = SsoService.StateLife,
                    });
                    return Results.Redirect(url!);
                }
                error = err;
            }
            return Results.Redirect(sso.PublicBase(ctx) + "/#/sso?ticket=" + await SsoService.TicketAsync(conn, p?.Id, null, error, ip));
        });

        api.MapGet("/auth/sso/callback", async (HttpContext ctx, Db db, SsoService sso, string? code, string? state, string? error) =>
        {
            await using var conn = await db.OpenAsync();
            var ip = ctx.Connection.RemoteIpAddress?.ToString() ?? "?";
            var cookie = ctx.Request.Cookies[SsoService.BindingCookie];
            ctx.Response.Cookies.Delete(SsoService.BindingCookie, new CookieOptions { Path = SsoService.CookiePath });
            SsoService.CallbackResult r;
            if (!string.IsNullOrEmpty(error))
                r = new(error == "access_denied" ? "Bạn đã huỷ đăng nhập." : "Nhà cung cấp báo lỗi: " + (error.Length > 100 ? error[..100] : error));
            else
            {
                try { r = await sso.CallbackAsync(conn, code, state, cookie); }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    ctx.RequestServices.GetRequiredService<ILogger<SsoService>>().LogError(e, "SSO: lỗi trang quay về.");
                    r = new("Không hoàn tất được đăng nhập SSO. Hãy thử lại.");
                }
            }
            return Results.Redirect(sso.PublicBase(ctx) + "/#/sso?ticket=" + await FinishAsync(conn, ctx, r, ip, logCancel: error != "access_denied"));
        });

        // SAML 2.0 (217): IdP gửi phản hồi (HTTP-POST). Đọc biểu mẫu trực tiếp (không ràng buộc form tự động — không cần antiforgery: phản hồi được ký,
        // gắn với yêu cầu dùng một lần của chính phần mềm).
        api.MapPost("/auth/sso/saml/acs", async (HttpContext ctx, Db db, SsoService sso) =>
        {
            await using var conn = await db.OpenAsync();
            var ip = ctx.Connection.RemoteIpAddress?.ToString() ?? "?";
            var cookie = ctx.Request.Cookies[SsoService.SamlCookie];
            if (cookie is not null)
                ctx.Response.Cookies.Delete(SsoService.SamlCookie, new CookieOptions { Path = SsoService.CookiePath, Secure = true, SameSite = SameSiteMode.None });
            SsoService.CallbackResult r;
            if (!ctx.Request.HasFormContentType) r = new("Phản hồi SAML phải gửi bằng biểu mẫu (HTTP-POST).");
            else
            {
                try
                {
                    var form = await ctx.Request.ReadFormAsync();
                    r = await sso.SamlAcsAsync(conn, ctx, form["SAMLResponse"].ToString(), form["RelayState"].ToString(), cookie);
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    ctx.RequestServices.GetRequiredService<ILogger<SsoService>>().LogError(e, "SAML: lỗi trang nhận phản hồi.");
                    r = new("Không hoàn tất được đăng nhập SAML. Hãy thử lại.");
                }
            }
            return Results.Redirect(sso.PublicBase(ctx) + "/#/sso?ticket=" + await FinishAsync(conn, ctx, r, ip, logCancel: true));
        });

        api.MapGet("/auth/sso/saml/{id:int}/metadata", async (HttpContext ctx, Db db, SsoService sso, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var p = await SsoService.ProviderAsync(conn, id);
            if (p is null || p.Kind != "saml") return Results.NotFound();
            return Results.Text(SamlRules.SpMetadata(sso.SpEntityId(ctx, p), sso.AcsUrl(ctx)), "application/samlmetadata+xml", Encoding.UTF8);
        });

        api.MapPost("/auth/sso/complete", async (HttpContext ctx, Db db, TokenService tokens, SessionGuard guard, SsoCompleteInput input) =>
        {
            await using var conn = await db.OpenAsync();
            var ip = ctx.Connection.RemoteIpAddress?.ToString() ?? "?";
            var t = await conn.QuerySingleOrDefaultAsync<(int? ProviderId, int? UserId, string? Error, string? Ip)>("""
                update sso_tickets set consumed_at = now() where token_hash = @h and consumed_at is null and expires_at > now()
                returning provider_id, user_id, error, ip
                """, new { h = SsoService.Sha(input.Ticket?.Trim() ?? "") });
            if (t == default) throw new ErpException("Mã đăng nhập SSO đã hết hạn hoặc đã dùng. Hãy đăng nhập lại.", 410);
            if (t.Error is not null) throw new ErpException(t.Error, 403);
            // Mã chỉ đổi được từ cùng địa chỉ IP đã quay về từ nhà cung cấp (lộ địa chỉ trang cũng không dùng được ở nơi khác).
            if (t.Ip != ip) throw new ErpException("Mã đăng nhập SSO không dùng được từ địa chỉ này. Hãy đăng nhập lại.", 410);
            var p = await SsoService.ProviderAsync(conn, t.ProviderId ?? 0);
            if (p is null || !p.Enabled || t.UserId is null) throw new ErpException("Nhà cung cấp đăng nhập đang tắt.", 403);
            var user = await conn.QuerySingleAsync<LoginUser>(LoginUser.Select + " where u.id = @id", new { id = t.UserId });
            if (LoginRules.IsLocked(user.LockedAt, user.LockedUntil, DateTime.UtcNow))
            {
                await LogFailureAsync(conn, ctx, user.Username, user.Id, "locked", p.Name);
                throw new ErpException(LoginRules.LockedMessage(user.LockedUntil?.ToLocalTime()), 423);
            }
            if (!user.IsActive)
            {
                await LogFailureAsync(conn, ctx, user.Username, user.Id, "disabled", p.Name);
                throw new ErpException("Tài khoản đã bị khoá.", 403);
            }
            var policy = await guard.PolicyAsync(conn);
            // Tin xác thực 2 lớp của nhà cung cấp (người dùng chọn 13/12): không hỏi lớp 2 ERP. Giới hạn IP kiểm trong IssueSessionAsync.
            var res = await SystemEndpoints.IssueSessionAsync(ctx, conn, tokens, guard, policy, user, "sso", 0, null, p.Id);
            await conn.ExecuteAsync("update sso_links set last_login_at = now() where provider_id = @pid and user_id = @uid; " +
                                    "update sso_providers set last_login_at = now() where id = @pid", new { pid = p.Id, uid = user.Id });
            return res;
        });
    }

    /// <summary>Quản trị (g = /admin/login-security, sys.admin).</summary>
    public static void Map(RouteGroupBuilder g)
    {
        g.MapGet("/sso", async (HttpContext ctx, Db db, SsoService sso) =>
        {
            await using var conn = await db.OpenAsync();
            var rows = await conn.QueryAsync<SsoProvider>($"select {SsoProvider.Columns} from sso_providers order by sort_order, name");
            var links = (await conn.QueryAsync<(int P, int N)>("select provider_id, count(*)::int from sso_links group by provider_id")).ToDictionary(x => x.P, x => x.N);
            return Results.Ok(new
            {
                providers = rows.Select(p => new
                {
                    id = p.Id, kind = p.Kind, name = p.Name, tenant = p.Tenant, authority = p.Authority, client_id = p.ClientId,
                    has_secret = !string.IsNullOrEmpty(p.ClientSecretEnc), scopes = p.Scopes, allowed_domains = p.AllowedDomains, match_by = p.MatchBy,
                    enabled = p.Enabled, sort_order = p.SortOrder, updated_at = p.UpdatedAt, last_login_at = p.LastLoginAt, links = links.GetValueOrDefault(p.Id),
                    end_session = p.EndSession,
                    saml_idp_entity_id = p.SamlIdpEntityId, saml_sso_url = p.SamlSsoUrl, saml_cert_pem = p.SamlCertPem, saml_email_attr = p.SamlEmailAttr,
                    saml_sp_entity_id = p.SamlSpEntityId,
                    saml = p.Kind != "saml" ? null : new
                    {
                        sp_entity_id = sso.SpEntityId(ctx, p), metadata_url = sso.SpMetadataUrl(ctx, p.Id),
                        certs = SamlRules.ParseCerts(p.SamlCertPem, out _)?.Select(c => new { subject = c.Subject, not_after = c.NotAfter, expired = c.NotAfter < DateTime.Now }).ToArray(),
                    },
                }),
                acs_url = sso.AcsUrl(ctx),
                redirect_uri = sso.RedirectUri(ctx), post_logout_uri = sso.PostLogoutUri(ctx),
                options = await conn.QuerySingleAsync("select sso_only, sso_only_admins from login_policy where id = 1"),
                public_base_configured = !string.IsNullOrWhiteSpace(ctx.RequestServices.GetRequiredService<IConfiguration>()["App:PublicBaseUrl"]),
                kinds = SsoRules.KindLabels.Select(kv => new { code = kv.Key, label = kv.Value }),
                match_modes = SsoRules.MatchLabels.Select(kv => new { code = kv.Key, label = kv.Value }),
                default_scopes = SsoRules.DefaultScopes,
            });
        });

        async Task<IResult> Save(HttpContext ctx, Db db, SsoService sso, int? id, SsoProviderInput i)
        {
            await using var conn = await db.OpenAsync();
            var cur = id is int k ? await SsoService.ProviderAsync(conn, k) ?? throw new ErpException("Không tìm thấy nhà cung cấp.", 404) : null;
            var kind = (i.Kind ?? "").Trim().ToLowerInvariant();
            var saml = kind == "saml";
            var enc = saml ? null : string.IsNullOrWhiteSpace(i.ClientSecret) ? cur?.ClientSecretEnc : sso.Protect(i.ClientSecret.Trim());
            if (SsoRules.Validate(i, !string.IsNullOrEmpty(enc)) is { } err) throw new ErpException(err);
            var args = new
            {
                id, kind, name = string.IsNullOrWhiteSpace(i.Name) ? SsoRules.DefaultName(kind) : i.Name.Trim(),
                tenant = kind == "microsoft" ? i.Tenant!.Trim() : null, authority = kind == "oidc" ? i.Authority!.Trim().TrimEnd('/') : null,
                client_id = saml ? "" : i.ClientId!.Trim(), enc, scopes = string.IsNullOrWhiteSpace(i.Scopes) ? null : SsoRules.ScopesOf(i.Scopes),
                domains = SsoRules.NormalizeDomains(i.AllowedDomains), match = string.IsNullOrWhiteSpace(i.MatchBy) ? "email" : i.MatchBy.Trim().ToLowerInvariant(),
                i.Enabled, sort = i.SortOrder, by = ctx.UserId(), EndSession = !saml && i.EndSession,
                sidp = saml ? i.SamlIdpEntityId!.Trim() : null, ssso = saml ? i.SamlSsoUrl!.Trim() : null,
                scert = saml ? string.Join("\n", SamlRules.ParseCerts(i.SamlCertPem, out _)!.Select(SamlRules.ToPem)) : null,
                sattr = saml && !string.IsNullOrWhiteSpace(i.SamlEmailAttr) ? i.SamlEmailAttr.Trim() : null,
                ssp = saml && !string.IsNullOrWhiteSpace(i.SamlSpEntityId) ? i.SamlSpEntityId.Trim() : null,
            };
            var newId = await conn.ExecuteScalarAsync<int>(id is null
                ? """
                  insert into sso_providers(kind, name, tenant, authority, client_id, client_secret_enc, scopes, allowed_domains, match_by, enabled, sort_order, end_session,
                      saml_idp_entity_id, saml_sso_url, saml_cert_pem, saml_email_attr, saml_sp_entity_id, updated_at, updated_by)
                  values (@kind, @name, @tenant, @authority, @client_id, @enc, @scopes, @domains, @match, @Enabled, @sort, @EndSession,
                      @sidp, @ssso, @scert, @sattr, @ssp, now(), @by) returning id
                  """
                : """
                  update sso_providers set kind = @kind, name = @name, tenant = @tenant, authority = @authority, client_id = @client_id, client_secret_enc = @enc,
                      scopes = @scopes, allowed_domains = @domains, match_by = @match, enabled = @Enabled, sort_order = @sort, end_session = @EndSession,
                      saml_idp_entity_id = @sidp, saml_sso_url = @ssso, saml_cert_pem = @scert, saml_email_attr = @sattr, saml_sp_entity_id = @ssp,
                      updated_at = now(), updated_by = @by
                  where id = @id returning id
                  """, args);
            sso.Forget(newId);
            await Audit.WriteAsync(conn, null, null, ctx.UserId(), id is null ? "create" : "update", "sso_provider", newId,
                $"{args.name} ({kind}){(args.Enabled ? " — bật" : " — tắt")}{(args.EndSession ? ", đăng xuất cả nhà cung cấp" : "")}{(saml ? $"; IdP {args.sidp}, SSO URL {args.ssso}" : "")}{(!string.IsNullOrWhiteSpace(i.ClientSecret) ? "; đổi client secret" : "")}");
            return Results.Ok(new { id = newId });
        }
        g.MapPost("/sso", (HttpContext ctx, Db db, SsoService sso, SsoProviderInput i) => Save(ctx, db, sso, null, i));
        g.MapPut("/sso/{id:int}", (HttpContext ctx, Db db, SsoService sso, int id, SsoProviderInput i) => Save(ctx, db, sso, id, i));

        // SSO bắt buộc (214). Bật khi chưa có nhà cung cấp nào đang bật → báo (không ai bị chặn nhưng dễ hiểu lầm là đã áp dụng).
        g.MapPut("/sso/options", async (HttpContext ctx, Db db, SsoOptionsInput i) =>
        {
            await using var conn = await db.OpenAsync();
            if (i.SsoOnly && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from sso_providers where enabled)"))
                throw new ErpException("Chưa có nhà cung cấp SSO nào đang bật — bật nhà cung cấp trước khi bắt buộc đăng nhập SSO.");
            await conn.ExecuteAsync("update login_policy set sso_only = @SsoOnly, sso_only_admins = @SsoOnlyAdmins, updated_at = now(), updated_by = @by where id = 1",
                new { i.SsoOnly, SsoOnlyAdmins = i.SsoOnly && i.SsoOnlyAdmins, by = ctx.UserId() });
            var linked = await conn.ExecuteScalarAsync<int>("""
                select count(distinct l.user_id)::int from sso_links l join sso_providers p on p.id = l.provider_id join users u on u.id = l.user_id
                where p.enabled and u.is_active and (not u.is_admin or @SsoOnlyAdmins)
                """, new { SsoOnlyAdmins = i.SsoOnly && i.SsoOnlyAdmins });
            await Audit.WriteAsync(conn, null, null, ctx.UserId(), "update", "login_policy", 1,
                i.SsoOnly ? $"bắt buộc đăng nhập SSO cho tài khoản đã gắn{(i.SsoOnlyAdmins ? ", kể cả quản trị" : " (trừ quản trị)")} — {linked} tài khoản" : "bỏ bắt buộc đăng nhập SSO");
            return Results.Ok(new { affected = i.SsoOnly ? linked : 0 });
        });

        g.MapDelete("/sso/{id:int}", async (HttpContext ctx, Db db, SsoService sso, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var p = await SsoService.ProviderAsync(conn, id) ?? throw new ErpException("Không tìm thấy nhà cung cấp.", 404);
            await conn.ExecuteAsync("delete from sso_providers where id = @id", new { id });
            sso.Forget(id);
            await Audit.WriteAsync(conn, null, null, ctx.UserId(), "delete", "sso_provider", id, $"{p.Name} ({p.Kind})");
            return Results.Ok();
        });

        // Kiểm tra: đọc cấu hình OpenID của nhà cung cấp (đã lưu) — không đăng nhập thử.
        g.MapPost("/sso/{id:int}/test", async (Db db, SsoService sso, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var p = await SsoService.ProviderAsync(conn, id) ?? throw new ErpException("Không tìm thấy nhà cung cấp.", 404);
            if (p.Kind == "saml")
            {
                var certs = SamlRules.ParseCerts(p.SamlCertPem, out var cerr);
                if (certs is null) return Results.Ok(new { ok = false, message = cerr });
                var expired = certs.Where(c => c.NotAfter < DateTime.Now).ToList();
                var info = string.Join("; ", certs.Select(c => $"{c.GetNameInfo(X509NameType.SimpleName, false)} (hết hạn {c.NotAfter:yyyy-MM-dd})"));
                return Results.Ok(new
                {
                    ok = expired.Count < certs.Count,
                    message = $"IdP {p.SamlIdpEntityId}, SSO URL {p.SamlSsoUrl}; chứng chỉ ký: {info}."
                              + (expired.Count > 0 ? $" Có {expired.Count} chứng chỉ đã hết hạn — cập nhật chứng chỉ mới của IdP." : "")
                              + " Đăng nhập thử bằng nút trên trang đăng nhập để kiểm tra đầy đủ.",
                });
            }
            sso.Forget(id);
            try
            {
                var cfg = await sso.ManagerOf(p).GetConfigurationAsync(CancellationToken.None);
                return Results.Ok(new
                {
                    ok = true, message = $"Đọc được cấu hình OpenID: issuer {cfg.Issuer}, {cfg.SigningKeys.Count} khoá ký.",
                    issuer = cfg.Issuer, authorization_endpoint = cfg.AuthorizationEndpoint, token_endpoint = cfg.TokenEndpoint,
                });
            }
            catch (Exception e)
            {
                var inner = e;
                while (inner.InnerException is not null) inner = inner.InnerException;
                return Results.Ok(new { ok = false, message = "Không đọc được cấu hình OpenID tại " + SsoRules.Authority(p) + "/.well-known/openid-configuration: " + inner.Message });
            }
        });

        // Đọc metadata XML của IdP (dán nội dung) → điền Entity ID, SSO URL, chứng chỉ ký. Không lưu.
        g.MapPost("/sso/saml/parse-metadata", (SamlMetadataInput i) =>
        {
            var (entityId, ssoUrl, certPem, err) = SamlRules.ParseIdpMetadata(i.Xml);
            if (err is not null && entityId is null) throw new ErpException(err);
            return Results.Ok(new { entity_id = entityId, sso_url = ssoUrl, cert_pem = certPem, warning = err });
        });

        g.MapGet("/sso/links", async (Db db) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select l.provider_id, p.name as provider, l.user_id, u.username, u.full_name, l.email, l.linked_at, l.last_login_at
                from sso_links l join sso_providers p on p.id = l.provider_id join users u on u.id = l.user_id
                order by p.name, u.username
                """));
        });

        // Gỡ gắn: lần đăng nhập SSO sau khớp lại theo email / tên đăng nhập (vd nhân viên được cấp lại tài khoản trên nhà cung cấp).
        g.MapDelete("/sso/links/{providerId:int}/{userId:int}", async (HttpContext ctx, Db db, int providerId, int userId) =>
        {
            await using var conn = await db.OpenAsync();
            var email = await conn.QuerySingleOrDefaultAsync<string>("delete from sso_links where provider_id = @providerId and user_id = @userId returning coalesce(email, '')",
                new { providerId, userId }) ?? throw new ErpException("Không tìm thấy liên kết.", 404);
            await Audit.WriteAsync(conn, null, null, ctx.UserId(), "unlink", "sso_provider", providerId, $"gỡ gắn tài khoản #{userId} ({email})");
            return Results.Ok();
        });
    }
}
