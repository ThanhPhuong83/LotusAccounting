using System.Data;
using System.Security.Cryptography;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record PasskeyLoginInput(string? Id, string? ClientDataJson, string? AuthenticatorData, string? Signature, string? UserHandle, string? DeviceToken = null);
public sealed record PasskeyRegisterInput(string? Name, string? ClientDataJson, string? AttestationObject, string[]? Transports);
public sealed record PasskeyRenameInput(string? Name);
public sealed record PasskeySettingsInput(bool Enabled, string? RpId, string? RpName, string[]? Origins, bool CountsAsMfa, int FreshMinutes);

/// <summary>
/// Đăng nhập bằng passkey (216): người dùng tự thêm passkey (phiên còn mới), đăng nhập không cần tên / mật khẩu (passkey có thể phát hiện),
/// quản trị bật / cấu hình tên miền và thu hồi passkey. Khoá đăng nhập sai, giới hạn IP, SSO bắt buộc, phải đổi mật khẩu vẫn áp dụng.
/// </summary>
public static class PasskeyEndpoints
{
    private const string SettingsSelect = """
        select enabled as "Enabled", rp_id as "RpId", rp_name as "RpName", origins as "Origins", counts_as_mfa as "CountsAsMfa", fresh_minutes as "FreshMinutes"
        from passkey_settings where id = 1
        """;

    /// <summary>Tuỳ chọn WebAuthn đưa thẳng cho navigator.credentials — giữ nguyên tên trường theo chuẩn W3C (không đổi sang snake_case như API chung).</summary>
    private static readonly System.Text.Json.JsonSerializerOptions WebAuthnJson = new(System.Text.Json.JsonSerializerDefaults.Web) { PropertyNamingPolicy = null };

    internal static Task<PasskeySettings> SettingsAsync(IDbConnection conn) => conn.QuerySingleAsync<PasskeySettings>(SettingsSelect);

    private static string Ip(HttpContext ctx) => ctx.Connection.RemoteIpAddress?.ToString() ?? "?";
    private static string? Ua(HttpContext ctx) => ctx.Request.Headers.UserAgent.ToString() is { Length: > 0 } a ? a[..Math.Min(a.Length, 400)] : null;

    private static async Task<byte[]> NewChallengeAsync(IDbConnection conn, string kind, int? userId, string ip)
    {
        var ch = RandomNumberGenerator.GetBytes(32);
        await conn.ExecuteAsync("""
            delete from passkey_challenges where expires_at < now() - interval '1 hour';
            insert into passkey_challenges(challenge, kind, user_id, ip, expires_at) values (@ch, @kind, @userId, @ip, @exp)
            """, new { ch, kind, userId, ip, exp = DateTime.UtcNow.Add(PasskeyRules.ChallengeLife) });
        return ch;
    }

    /// <summary>Dùng thử thách (một lần, còn hạn, đúng loại / người). Không có → null.</summary>
    private static Task<long?> ConsumeChallengeAsync(IDbConnection conn, byte[] ch, string kind, int? userId)
        => conn.ExecuteScalarAsync<long?>("""
            update passkey_challenges set used_at = now()
            where challenge = @ch and kind = @kind and used_at is null and expires_at > now() and user_id is not distinct from @userId
            returning id
            """, new { ch, kind, userId });

    private static async Task LogFailureAsync(IDbConnection conn, HttpContext ctx, string? username, int? userId, string reason, string detail)
    {
        var ip = Ip(ctx);
        await conn.ExecuteAsync("insert into login_failures(username, user_id, reason, ip, user_agent) values (@u, @userId, @reason, @ip, @ua)",
            new { u = username ?? "(passkey)", userId, reason, ip, ua = Ua(ctx) });
        await Audit.WriteAsync(conn, null, null, userId, reason is "disabled" ? "login_blocked" : "login_failed", "auth", null, $"{username ?? "(passkey)"} — {ip} — passkey: {detail}");
    }

    public static void Map(RouteGroupBuilder api)
    {
        // ---------------- Đăng nhập (chưa có phiên) ----------------
        api.MapGet("/auth/passkey/config", async (Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var s = await SettingsAsync(conn);
            return Results.Ok(new { enabled = s.Enabled });
        });

        api.MapPost("/auth/passkey/options", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var s = await SettingsAsync(conn);
            if (!s.Enabled) throw new ErpException("Chưa bật đăng nhập bằng passkey.", 404);
            var ip = Ip(ctx);
            if (await conn.ExecuteScalarAsync<int>("select count(*)::int from passkey_challenges where ip = @ip and kind = 'login' and created_at > now() - interval '1 minute'",
                    new { ip }) >= PasskeyRules.MaxLoginOptionsPerMinute)
                throw new ErpException("Thử đăng nhập bằng passkey quá nhiều lần. Đợi một phút rồi thử lại.", 429);
            var ch = await NewChallengeAsync(conn, "login", null, ip);
            return Results.Json(new
            {
                public_key = new
                {
                    challenge = PasskeyRules.B64Url(ch), rpId = s.RpId, timeout = (int)PasskeyRules.ChallengeLife.TotalMilliseconds,
                    userVerification = "required", allowCredentials = Array.Empty<object>(),
                },
            }, WebAuthnJson);
        });

        api.MapPost("/auth/passkey/login", async (HttpContext ctx, Db db, TokenService tokens, SessionGuard guard, PasskeyLoginInput i) =>
        {
            await using var conn = await db.OpenAsync();
            var s = await SettingsAsync(conn);
            if (!s.Enabled) throw new ErpException("Chưa bật đăng nhập bằng passkey.", 404);
            byte[] credId, cdj, ad, sig;
            byte[]? handle;
            (string Type, byte[] Challenge, string Origin, bool CrossOrigin) cd;
            try
            {
                credId = PasskeyRules.FromB64Url(i.Id);
                cdj = PasskeyRules.FromB64Url(i.ClientDataJson);
                ad = PasskeyRules.FromB64Url(i.AuthenticatorData);
                sig = PasskeyRules.FromB64Url(i.Signature);
                handle = string.IsNullOrEmpty(i.UserHandle) ? null : PasskeyRules.FromB64Url(i.UserHandle);
                cd = PasskeyRules.ReadClientData(cdj);
            }
            catch (FormatException) { throw new ErpException("Dữ liệu passkey không hợp lệ."); }
            if (await ConsumeChallengeAsync(conn, cd.Challenge, "login", null) is null)
                throw new ErpException("Phiên đăng nhập bằng passkey đã hết hạn. Bấm lại nút đăng nhập bằng passkey.", 410);

            var pk = await conn.QuerySingleOrDefaultAsync<(long Id, int UserId, byte[] PublicKey, long SignCount, string Name)>(
                "select id, user_id, public_key, sign_count, name from user_passkeys where credential_id = @credId", new { credId });
            if (pk == default)
            {
                await LogFailureAsync(conn, ctx, null, null, "passkey", "không có trên hệ thống");
                throw new ErpException("Passkey này không còn trên hệ thống (đã bị xoá hoặc thuộc phần mềm khác). Đăng nhập bằng mật khẩu rồi thêm lại passkey.", 401);
            }
            var user = await conn.QuerySingleAsync<LoginUser>(LoginUser.Select + " where u.id = @id", new { id = pk.UserId });
            var policy = await guard.PolicyAsync(conn);
            await LoginSecurityEndpoints.PurgeAsync(conn, policy);
            if (LoginRules.IsLocked(user.LockedAt, user.LockedUntil, DateTime.UtcNow))
            {
                await LogFailureAsync(conn, ctx, user.Username, user.Id, "locked", "tài khoản đang khoá");
                throw new ErpException(LoginRules.LockedMessage(user.LockedUntil?.ToLocalTime()), 423);
            }
            var userHandle = await conn.ExecuteScalarAsync<byte[]?>("select handle from passkey_user_handles where user_id = @Id", new { user.Id });
            string? err = null;
            AuthData? res = null;
            if (handle is not null && (userHandle is null || !CryptographicOperations.FixedTimeEquals(handle, userHandle)))
                err = "Passkey không khớp tài khoản.";
            else
                res = PasskeyRules.VerifyAssertion(cdj, ad, sig, cd.Challenge, pk.PublicKey, s, out err);
            if (res is null)
            {
                // Chữ ký / dữ liệu sai: tính như một lần đăng nhập sai của tài khoản (cùng ngưỡng khoá).
                var (count, lockedAt, lockedUntil, locked) = LoginRules.AfterFailure(user.LockedAt is null ? user.FailedCount : 0, policy, DateTime.UtcNow);
                await conn.ExecuteAsync("update users set failed_count = @count, locked_at = @lockedAt, locked_until = @lockedUntil where id = @Id",
                    new { count, lockedAt, lockedUntil, user.Id });
                await LogFailureAsync(conn, ctx, user.Username, user.Id, "passkey", err!);
                if (locked)
                {
                    await Audit.WriteAsync(conn, null, null, user.Id, "account_locked", "user", user.Id, $"sai {count} lần liên tiếp (gồm passkey)");
                    throw new ErpException(LoginRules.LockedMessage(lockedUntil?.ToLocalTime()), 423);
                }
                throw new ErpException("Không đăng nhập được bằng passkey: " + err, 401);
            }
            if (!PasskeyRules.SignCountOk(pk.SignCount, res.SignCount))
            {
                await LogFailureAsync(conn, ctx, user.Username, user.Id, "passkey", $"bộ đếm chữ ký lùi ({res.SignCount} ≤ {pk.SignCount}) — nghi thiết bị bị sao chép");
                await Audit.WriteAsync(conn, null, null, user.Id, "passkey_clone_suspected", "user", user.Id, $"{pk.Name}: bộ đếm {res.SignCount} ≤ {pk.SignCount}");
                throw new ErpException("Passkey bị từ chối: dấu hiệu thiết bị bị sao chép. Xoá passkey này và liên hệ quản trị.", 401);
            }
            await conn.ExecuteAsync("""
                update user_passkeys set sign_count = @c, backed_up = @b, last_used_at = now(), last_ip = @ip where id = @Id
                """, new { c = (long)res.SignCount, b = res.BackedUp, ip = Ip(ctx), pk.Id });
            if (!user.IsActive)
            {
                await LogFailureAsync(conn, ctx, user.Username, user.Id, "disabled", "tài khoản ngừng hoạt động");
                throw new ErpException("Tài khoản đã bị khoá.", 403);
            }
            // SSO bắt buộc, giới hạn IP: kiểm trước khi hỏi lớp 2 (IssueSessionAsync kiểm lại lần cuối).
            await SystemEndpoints.SsoOnlyCheckAsync(ctx, conn, user);
            await SystemEndpoints.IpCheckAsync(ctx, conn, user, () => LogFailureAsync(conn, ctx, user.Username, user.Id, "ip", "ngoài dải IP"));
            if (!s.CountsAsMfa)
            {
                var mp = await guard.MfaPolicyAsync(conn);
                var ms = await MfaService.StateAsync(conn, user.Id);
                if (MfaRules.Required(mp, ms.Enrolled, user.IsAdmin, user.RoleId))
                {
                    if (await MfaService.TrustedDeviceAsync(conn, user.Id, i.DeviceToken, mp))
                        return await SystemEndpoints.IssueSessionAsync(ctx, conn, tokens, guard, policy, user, "passkey-trusted-device", 0, null);
                    var ch = await MfaService.StartChallengeAsync(conn, user, mp, ms, Ip(ctx), Ua(ctx), "passkey");
                    await Audit.WriteAsync(conn, null, null, user.Id, "login_mfa_challenge", "auth", null, $"{user.Username} — {Ip(ctx)} — passkey");
                    return Results.Ok(new { mfa = ch });
                }
            }
            return await SystemEndpoints.IssueSessionAsync(ctx, conn, tokens, guard, policy, user, "passkey", 0, null);
        });

        // ---------------- Passkey của tôi (đã đăng nhập) ----------------
        var me = api.MapGroup("/auth/me/passkeys").RequireAuthorization();

        me.MapGet("", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var s = await SettingsAsync(conn);
            var rows = await conn.QueryAsync("""
                select id, name, created_at, last_used_at, last_ip, transports, backup_eligible, backed_up from user_passkeys where user_id = @id order by created_at
                """, new { id = ctx.UserId() });
            var login = ctx.Sid() is Guid sid ? await conn.ExecuteScalarAsync<DateTime?>("select login_at from login_sessions where sid = @sid", new { sid }) : null;
            return Results.Ok(new
            {
                enabled = s.Enabled, counts_as_mfa = s.CountsAsMfa, fresh_minutes = s.FreshMinutes, max = PasskeyRules.MaxPerUser,
                fresh = login is DateTime l && DateTime.UtcNow - l <= TimeSpan.FromMinutes(s.FreshMinutes),
                passkeys = rows,
            });
        });

        me.MapPost("/options", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var s = await SettingsAsync(conn);
            if (!s.Enabled) throw new ErpException("Quản trị chưa bật đăng nhập bằng passkey.");
            var id = ctx.UserId();
            await RequireFreshAsync(conn, ctx, s);
            var existing = (await conn.QueryAsync<byte[]>("select credential_id from user_passkeys where user_id = @id", new { id })).ToList();
            if (existing.Count >= PasskeyRules.MaxPerUser) throw new ErpException($"Mỗi tài khoản tối đa {PasskeyRules.MaxPerUser} passkey. Xoá passkey không dùng trước.", 409);
            var handle = await conn.ExecuteScalarAsync<byte[]?>("select handle from passkey_user_handles where user_id = @id", new { id });
            if (handle is null)
            {
                handle = RandomNumberGenerator.GetBytes(32);
                await conn.ExecuteAsync("insert into passkey_user_handles(user_id, handle) values (@id, @handle)", new { id, handle });
            }
            var u = await conn.QuerySingleAsync<(string Username, string? FullName)>("select username, full_name from users where id = @id", new { id });
            var ch = await NewChallengeAsync(conn, "register", id, Ip(ctx));
            return Results.Json(new
            {
                public_key = new
                {
                    challenge = PasskeyRules.B64Url(ch),
                    rp = new { id = s.RpId, name = string.IsNullOrWhiteSpace(s.RpName) ? "Scarlet Sails ERP" : s.RpName },
                    user = new { id = PasskeyRules.B64Url(handle), name = u.Username, displayName = string.IsNullOrWhiteSpace(u.FullName) ? u.Username : u.FullName },
                    pubKeyCredParams = PasskeyRules.SupportedAlgs.Select(a => new { type = "public-key", alg = a }),
                    timeout = (int)PasskeyRules.ChallengeLife.TotalMilliseconds,
                    attestation = "none",
                    authenticatorSelection = new { residentKey = "required", requireResidentKey = true, userVerification = "required" },
                    excludeCredentials = existing.Select(c => new { type = "public-key", id = PasskeyRules.B64Url(c) }),
                },
            }, WebAuthnJson);
        });

        me.MapPost("", async (HttpContext ctx, Db db, PasskeyRegisterInput i) =>
        {
            if (PasskeyRules.ValidateName(i.Name) is { } nameErr) throw new ErpException(nameErr);
            await using var conn = await db.OpenAsync();
            var s = await SettingsAsync(conn);
            if (!s.Enabled) throw new ErpException("Quản trị chưa bật đăng nhập bằng passkey.");
            var id = ctx.UserId();
            await RequireFreshAsync(conn, ctx, s);
            byte[] cdj, att;
            (string Type, byte[] Challenge, string Origin, bool CrossOrigin) cd;
            try
            {
                cdj = PasskeyRules.FromB64Url(i.ClientDataJson);
                att = PasskeyRules.FromB64Url(i.AttestationObject);
                cd = PasskeyRules.ReadClientData(cdj);
            }
            catch (FormatException) { throw new ErpException("Dữ liệu passkey không hợp lệ."); }
            if (await ConsumeChallengeAsync(conn, cd.Challenge, "register", id) is null)
                throw new ErpException("Phiên thêm passkey đã hết hạn. Bấm Thêm passkey lại.", 410);
            var reg = PasskeyRules.VerifyRegistration(cdj, att, cd.Challenge, s, out var err) ?? throw new ErpException("Không thêm được passkey: " + err);
            if (await conn.ExecuteScalarAsync<int>("select count(*)::int from user_passkeys where user_id = @id", new { id }) >= PasskeyRules.MaxPerUser)
                throw new ErpException($"Mỗi tài khoản tối đa {PasskeyRules.MaxPerUser} passkey.", 409);
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from user_passkeys where credential_id = @c)", new { c = reg.CredentialId }))
                throw new ErpException("Passkey này đã được thêm.", 409);
            var transports = (i.Transports ?? []).Where(t => t is { Length: > 0 and <= 20 }).Distinct().Take(8).ToArray();
            var name = i.Name!.Trim();
            var newId = await conn.ExecuteScalarAsync<long>("""
                insert into user_passkeys(user_id, credential_id, public_key, alg, sign_count, transports, aaguid, backup_eligible, backed_up, name, created_ip)
                values (@id, @CredentialId, @CoseKey, @Alg, @cnt, @transports, @Aaguid, @BackupEligible, @BackedUp, @name, @ip) returning id
                """, new { id, reg.CredentialId, reg.CoseKey, reg.Alg, cnt = (long)reg.SignCount, transports, reg.Aaguid, reg.BackupEligible, reg.BackedUp, name, ip = Ip(ctx) });
            await Audit.WriteAsync(conn, null, null, id, "passkey_add", "user", id, $"thêm passkey \"{name}\" ({(reg.Alg == PasskeyRules.AlgEs256 ? "ES256" : "RS256")}{(reg.BackupEligible ? ", đồng bộ" : "")})");
            return Results.Ok(new { id = newId });
        });

        me.MapPut("/{pid:long}", async (HttpContext ctx, Db db, long pid, PasskeyRenameInput i) =>
        {
            if (PasskeyRules.ValidateName(i.Name) is { } nameErr) throw new ErpException(nameErr);
            await using var conn = await db.OpenAsync();
            var old = await conn.ExecuteScalarAsync<string?>("""
                with o as (select name from user_passkeys where id = @pid and user_id = @uid)
                update user_passkeys set name = @name where id = @pid and user_id = @uid returning (select name from o)
                """, new { pid, uid = ctx.UserId(), name = i.Name!.Trim() }) ?? throw new ErpException("Không tìm thấy passkey.", 404);
            await Audit.WriteAsync(conn, null, null, ctx.UserId(), "passkey_rename", "user", ctx.UserId(), $"\"{old}\" → \"{i.Name!.Trim()}\"");
            return Results.Ok();
        });

        me.MapDelete("/{pid:long}", async (HttpContext ctx, Db db, long pid) =>
        {
            await using var conn = await db.OpenAsync();
            var name = await conn.ExecuteScalarAsync<string?>("delete from user_passkeys where id = @pid and user_id = @uid returning name", new { pid, uid = ctx.UserId() })
                       ?? throw new ErpException("Không tìm thấy passkey.", 404);
            await Audit.WriteAsync(conn, null, null, ctx.UserId(), "passkey_remove", "user", ctx.UserId(), $"xoá passkey \"{name}\"");
            return Results.Ok();
        });
    }

    /// <summary>Thêm passkey cần phiên mới đăng nhập (kẻ lấy được phiên cũ không tự gắn passkey của mình để vào lâu dài).</summary>
    private static async Task RequireFreshAsync(IDbConnection conn, HttpContext ctx, PasskeySettings s)
    {
        var login = ctx.Sid() is Guid sid ? await conn.ExecuteScalarAsync<DateTime?>("select login_at from login_sessions where sid = @sid", new { sid }) : null;
        if (login is not DateTime l || DateTime.UtcNow - l > TimeSpan.FromMinutes(s.FreshMinutes))
            throw new ErpException($"Để thêm passkey, hãy đăng xuất rồi đăng nhập lại (thêm passkey trong vòng {s.FreshMinutes} phút sau khi đăng nhập).", 403);
    }

    /// <summary>Quản trị (g = /admin/login-security, sys.admin).</summary>
    public static void MapAdmin(RouteGroupBuilder g)
    {
        g.MapGet("/passkeys", async (Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var s = await conn.QuerySingleAsync(SettingsSelect.Replace("from passkey_settings", ", updated_at as \"UpdatedAt\" from passkey_settings"));
            var rows = await conn.QueryAsync("""
                select p.id, p.user_id, u.username, u.full_name, p.name, p.created_at, p.last_used_at, p.last_ip, p.backup_eligible, p.backed_up, p.transports
                from user_passkeys p join users u on u.id = p.user_id order by u.username, p.created_at
                """);
            return Results.Ok(new { settings = s, passkeys = rows });
        });

        g.MapPut("/passkeys/settings", async (HttpContext ctx, Db db, SessionGuard guard, PasskeySettingsInput i) =>
        {
            var s = new PasskeySettings
            {
                Enabled = i.Enabled, RpId = string.IsNullOrWhiteSpace(i.RpId) ? null : i.RpId.Trim().ToLowerInvariant(),
                RpName = string.IsNullOrWhiteSpace(i.RpName) ? null : i.RpName.Trim(),
                Origins = (i.Origins ?? []).Select(o => o.Trim()).Where(o => o.Length > 0).Distinct().ToArray(),
                CountsAsMfa = i.CountsAsMfa, FreshMinutes = i.FreshMinutes,
            };
            var errs = PasskeyRules.Validate(s);
            if (errs.Count > 0) throw new ErpException(string.Join(" ", errs));
            s.Origins = s.Origins.Select(PasskeyRules.NormalizeOrigin).Distinct().ToArray();
            await using var conn = await db.OpenAsync();
            var oldRp = await conn.ExecuteScalarAsync<string?>("select rp_id from passkey_settings where id = 1");
            await conn.ExecuteAsync("""
                update passkey_settings set enabled = @Enabled, rp_id = @RpId, rp_name = @RpName, origins = @Origins, counts_as_mfa = @CountsAsMfa,
                    fresh_minutes = @FreshMinutes, updated_at = now(), updated_by = @by where id = 1
                """, new { s.Enabled, s.RpId, s.RpName, s.Origins, s.CountsAsMfa, s.FreshMinutes, by = ctx.UserId() });
            await Audit.WriteAsync(conn, null, null, ctx.UserId(), "update", "passkey_settings", 1,
                $"bật {s.Enabled}, RP ID {s.RpId ?? "—"}, trang {string.Join(", ", s.Origins)}, tính là 2 lớp {s.CountsAsMfa}, thêm trong {s.FreshMinutes} phút");
            var count = await conn.ExecuteScalarAsync<int>("select count(*)::int from user_passkeys");
            return Results.Ok(new
            {
                // Đổi RP ID: passkey đã thêm gắn với tên miền cũ, không dùng được nữa.
                rp_changed_warning = oldRp is not null && s.RpId is not null && oldRp != s.RpId && count > 0
                    ? $"Đã đổi RP ID từ {oldRp} sang {s.RpId}: {count} passkey đã thêm gắn với tên miền cũ sẽ không đăng nhập được — người dùng cần thêm lại."
                    : null,
            });
        });

        g.MapDelete("/passkeys/{pid:long}", async (HttpContext ctx, Db db, long pid) =>
        {
            await using var conn = await db.OpenAsync();
            var r = await conn.QuerySingleOrDefaultAsync<(int UserId, string Name)>("delete from user_passkeys where id = @pid returning user_id, name", new { pid });
            if (r == default) throw new ErpException("Không tìm thấy passkey.", 404);
            await Audit.WriteAsync(conn, null, null, ctx.UserId(), "passkey_remove", "user", r.UserId, $"quản trị thu hồi passkey \"{r.Name}\"");
            return Results.Ok();
        });
    }
}
