using System.Data;
using Dapper;
using Microsoft.AspNetCore.DataProtection;
using QRCoder;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record MfaPolicyInput(string Mode, int[]? RoleIds, bool Admins, bool AllowTotp, bool AllowEmail, int TrustedDays, int? MailCompanyId);
public sealed record MfaChallengeInput(string Challenge);
public sealed record MfaVerifyInput(string Challenge, string Method, string Code, bool TrustDevice = false);
public sealed record MfaCodeInput(string Code);
public sealed record MfaPasswordInput(string Password);

/// <summary>Tài khoản đã qua mật khẩu (dùng chung cho đăng nhập một bước và bước xác minh lớp 2).</summary>
internal sealed class LoginUser
{
    public int Id { get; set; }
    public string Username { get; set; } = "";
    public string FullName { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public bool IsAdmin { get; set; }
    public bool IsActive { get; set; }
    public string[] Permissions { get; set; } = [];
    public int FailedCount { get; set; }
    public DateTime? LockedAt { get; set; }
    public DateTime? LockedUntil { get; set; }
    public int? RoleId { get; set; }
    public string? Email { get; set; }
    public bool MustChangePassword { get; set; }

    public const string Select = """
        select u.id as "Id", u.username as "Username", u.full_name as "FullName", u.password_hash as "PasswordHash",
               u.is_admin as "IsAdmin", u.is_active as "IsActive", coalesce(r.permissions, '{}') as "Permissions",
               u.failed_count as "FailedCount", u.locked_at as "LockedAt", u.locked_until as "LockedUntil", u.role_id as "RoleId", u.email as "Email",
               u.must_change_password as "MustChangePassword"
        from users u left join roles r on r.id = u.role_id
        """;
}

/// <summary>Cài đặt 2 lớp của một tài khoản (lớp có setter: Dapper không dựng record có tham số mảng).</summary>
internal sealed class UserMfaState
{
    public string? TotpSecretEnc { get; set; }
    public DateTime? TotpEnabledAt { get; set; }
    public string? PendingSecretEnc { get; set; }
    public long LastStep { get; set; }
    public string[] RecoveryHashes { get; set; } = [];
    public bool Enrolled => TotpSecretEnc is not null && TotpEnabledAt is not null;
    public static UserMfaState None => new();
}

/// <summary>
/// Xác thực 2 lớp (182): thử thách sau mật khẩu, mã TOTP / email / khôi phục, cài ứng dụng xác thực, thiết bị tin cậy, cấp phiên đăng nhập.
/// Bí mật TOTP mã hoá bằng ASP.NET Data Protection (khoá ở DataProtection:KeysPath — mất khoá thì người dùng phải cài lại).
/// </summary>
public sealed class MfaService(IDataProtectionProvider dp, IConfiguration config)
{
    private readonly IDataProtector _protector = dp.CreateProtector("ScarletSails.Erp.Mfa.v1");
    private string Issuer => config["Mfa:Issuer"] is { Length: > 0 } s ? s : "Scarlet Sails ERP";

    internal static async Task<UserMfaState> StateAsync(IDbConnection conn, int userId, IDbTransaction? tx = null)
        => await conn.QuerySingleOrDefaultAsync<UserMfaState>("""
            select totp_secret_enc as "TotpSecretEnc", totp_enabled_at as "TotpEnabledAt", pending_secret_enc as "PendingSecretEnc",
                   last_step as "LastStep", recovery_hashes as "RecoveryHashes"
            from user_mfa where user_id = @userId
            """, new { userId }, tx) ?? UserMfaState.None;

    public string Protect(string secret) => _protector.Protect(secret);

    private string? Unprotect(string? enc)
    {
        if (enc is null) return null;
        try { return _protector.Unprotect(enc); }
        catch (System.Security.Cryptography.CryptographicException)
        {
            // Mất / đổi khoá Data Protection: bí mật cũ không giải được — quản trị đặt lại 2 lớp cho người dùng.
            throw new ErpException("Không đọc được cài đặt xác thực 2 lớp của tài khoản (khoá mã hoá máy chủ đã thay đổi). Liên hệ quản trị để đặt lại.", 409);
        }
    }

    public object EnrollView(string secret, string account)
    {
        var uri = MfaRules.OtpAuthUri(Issuer, account, secret);
        using var gen = new QRCodeGenerator();
        using var data = gen.CreateQrCode(uri, QRCodeGenerator.ECCLevel.M);
        var png = new PngByteQRCode(data).GetGraphic(6);
        return new { secret, otpauth_uri = uri, qr = "data:image/png;base64," + Convert.ToBase64String(png) };
    }

    /// <summary>Kiểm mã TOTP với bí mật đã cài; khớp thì ghi bước đã dùng (chống dùng lại mã, kể cả hai yêu cầu đồng thời).</summary>
    internal async Task<bool> CheckTotpAsync(IDbConnection conn, int userId, UserMfaState st, string code)
    {
        if (!st.Enrolled) return false;
        var step = MfaRules.MatchStep(Unprotect(st.TotpSecretEnc)!, code, st.LastStep, DateTime.UtcNow);
        if (step == 0) return false;
        return await conn.ExecuteAsync("update user_mfa set last_step = @step where user_id = @userId and last_step < @step", new { step, userId }) == 1;
    }

    internal static async Task<bool> UseRecoveryAsync(IDbConnection conn, int userId, string code)
    {
        var n = MfaRules.NormalizeRecovery(code);
        if (n.Length != 10) return false;
        var h = MfaRules.Hash(n);
        return await conn.ExecuteAsync("""
            update user_mfa set recovery_hashes = array_remove(recovery_hashes, @h), updated_at = now() where user_id = @userId and @h = any(recovery_hashes)
            """, new { h, userId }) == 1;
    }

    /// <summary>Bật TOTP với bí mật đã xác nhận mã đầu tiên; trả 10 mã khôi phục mới (chỉ hiện một lần).</summary>
    internal async Task<List<string>> EnableTotpAsync(IDbConnection conn, int userId, string secret, long step)
    {
        var codes = MfaRules.NewRecoveryCodes();
        await conn.ExecuteAsync("""
            insert into user_mfa(user_id, totp_secret_enc, totp_enabled_at, last_step, recovery_hashes, updated_at)
            values (@userId, @enc, now(), @step, @hashes, now())
            on conflict (user_id) do update set totp_secret_enc = excluded.totp_secret_enc, totp_enabled_at = now(), pending_secret_enc = null,
                pending_at = null, last_step = excluded.last_step, recovery_hashes = excluded.recovery_hashes, updated_at = now()
            """, new { userId, enc = Protect(secret), step, hashes = codes.Select(c => MfaRules.Hash(MfaRules.NormalizeRecovery(c))).ToArray() });
        return codes;
    }

    internal static async Task<List<string>> NewRecoveryAsync(IDbConnection conn, int userId)
    {
        var codes = MfaRules.NewRecoveryCodes();
        await conn.ExecuteAsync("update user_mfa set recovery_hashes = @hashes, updated_at = now() where user_id = @userId",
            new { userId, hashes = codes.Select(c => MfaRules.Hash(MfaRules.NormalizeRecovery(c))).ToArray() });
        return codes;
    }

    /// <summary>Thiết bị tin cậy còn hạn của tài khoản (chính sách cho ghi nhớ thiết bị).</summary>
    internal static async Task<bool> TrustedDeviceAsync(IDbConnection conn, int userId, string? deviceToken, MfaPolicy p)
    {
        if (p.TrustedDays <= 0 || string.IsNullOrWhiteSpace(deviceToken) || deviceToken.Length > 100) return false;
        return await conn.ExecuteAsync("""
            update mfa_trusted_devices set last_used_at = now()
            where token_hash = @h and user_id = @userId and revoked_at is null and expires_at > now()
            """, new { h = MfaRules.Hash(deviceToken), userId }) == 1;
    }

    /// <summary>Tạo thử thách sau khi mật khẩu đúng. Không có cách xác minh nào (không email, chính sách không cho cài ứng dụng) → báo lỗi.</summary>
    /// <param name="firstFactor">Bước 1 đã qua: password (mật khẩu ERP) hoặc ldap (189) — phiên cấp sau bước 2 ghi theo đó.</param>
    internal static async Task<object> StartChallengeAsync(IDbConnection conn, LoginUser u, MfaPolicy p, UserMfaState st, string ip, string? ua,
        string firstFactor = "password")
    {
        var hasEmail = MfaRules.IsEmail(u.Email);
        var methods = MfaRules.Methods(p, st.Enrolled, hasEmail, st.RecoveryHashes.Length);
        var mustEnroll = !st.Enrolled && p.AllowTotp;
        if (methods.Count == 0 && !mustEnroll)
            throw new ErpException("Tài khoản phải xác thực 2 lớp nhưng chưa có email nhận mã và chính sách không cho cài ứng dụng xác thực — liên hệ quản trị.", 403);
        var token = MfaRules.NewToken();
        await conn.ExecuteAsync("""
            insert into mfa_challenges(token_hash, user_id, expires_at, ip, user_agent, first_factor) values (@h, @Id, @exp, @ip, @ua, @firstFactor)
            """, new { h = MfaRules.Hash(token), u.Id, exp = DateTime.UtcNow.Add(MfaRules.ChallengeLife), ip, ua, firstFactor });
        return new
        {
            challenge = token, methods, can_enroll = mustEnroll, must_enroll = methods.Count == 0,
            email_masked = hasEmail && p.AllowEmail ? MfaRules.MaskEmail(u.Email!) : null,
            trusted_days = p.TrustedDays, expires_in = (int)MfaRules.ChallengeLife.TotalSeconds,
        };
    }

    private sealed record ChallengeRow(long Id, int UserId, DateTime ExpiresAt, int Attempts, string? EmailCodeHash, DateTime? EmailExpiresAt,
        int EmailSends, DateTime? EmailLastSentAt, string? PendingSecretEnc, DateTime? UsedAt, string FirstFactor);

    private static async Task<ChallengeRow> ChallengeAsync(IDbConnection conn, string? token)
    {
        var c = string.IsNullOrWhiteSpace(token) || token.Length > 100 ? null : await conn.QuerySingleOrDefaultAsync<ChallengeRow>("""
            select id as "Id", user_id as "UserId", expires_at as "ExpiresAt", attempts as "Attempts", email_code_hash as "EmailCodeHash",
                   email_expires_at as "EmailExpiresAt", email_sends as "EmailSends", email_last_sent_at as "EmailLastSentAt",
                   pending_secret_enc as "PendingSecretEnc", used_at as "UsedAt", first_factor as "FirstFactor"
            from mfa_challenges where token_hash = @h
            """, new { h = MfaRules.Hash(token) });
        if (c is null || c.UsedAt is not null || c.ExpiresAt <= DateTime.UtcNow)
            throw new ErpException("Phiên xác minh đã hết hạn. Hãy đăng nhập lại.", 410);
        if (c.Attempts >= MfaRules.MaxAttempts) throw new ErpException("Nhập sai quá nhiều lần. Hãy đăng nhập lại.", 410);
        return c;
    }

    private static async Task<LoginUser> ActiveUserAsync(IDbConnection conn, int userId)
    {
        var u = await conn.QuerySingleOrDefaultAsync<LoginUser>(LoginUser.Select + " where u.id = @userId", new { userId });
        if (u is null || !u.IsActive) throw new ErpException("Tài khoản đã bị khoá.", 403);
        if (LoginRules.IsLocked(u.LockedAt, u.LockedUntil, DateTime.UtcNow)) throw new ErpException(LoginRules.LockedMessage(u.LockedUntil?.ToLocalTime()), 423);
        return u;
    }

    public static void Map(RouteGroupBuilder api)
    {
        // ---------------- Bước 2 của đăng nhập (chưa có phiên) ----------------
        api.MapPost("/auth/mfa/send-email", async (Db db, SessionGuard guard, MfaChallengeInput i) =>
        {
            await using var conn = await db.OpenAsync();
            var c = await ChallengeAsync(conn, i.Challenge);
            var p = await guard.MfaPolicyAsync(conn);
            if (!p.AllowEmail) throw new ErpException("Chính sách không cho nhận mã qua email.");
            if (c.EmailSends >= MfaRules.MaxEmailSends) throw new ErpException("Đã gửi mã quá số lần cho phép. Hãy đăng nhập lại.", 410);
            if (c.EmailLastSentAt is DateTime last && (DateTime.UtcNow - last).TotalSeconds < MfaRules.EmailResendSeconds)
                throw new ErpException($"Vui lòng chờ {MfaRules.EmailResendSeconds - (int)(DateTime.UtcNow - last).TotalSeconds} giây rồi gửi lại.", 429);
            var u = await ActiveUserAsync(conn, c.UserId);
            if (!MfaRules.IsEmail(u.Email)) throw new ErpException("Tài khoản chưa có email để nhận mã — dùng ứng dụng xác thực hoặc liên hệ quản trị.");
            if (p.MailCompanyId is not int companyId) throw new ErpException("Quản trị chưa chọn cấu hình thư để gửi mã xác minh.");
            var s = await Mailer.LoadAsync(conn, companyId);
            var code = MfaRules.NewEmailCode();
            var minutes = (int)MfaRules.EmailCodeLife.TotalMinutes;
            // Ghi trước rồi gửi: gửi lỗi thì mã cũ / mới đều không dùng được ngoài email, người dùng gửi lại.
            await conn.ExecuteAsync("""
                update mfa_challenges set email_code_hash = @h, email_expires_at = @exp, email_last_sent_at = now(), email_sends = email_sends + 1 where id = @Id
                """, new { h = MfaRules.Hash(code), exp = DateTime.UtcNow.Add(MfaRules.EmailCodeLife), c.Id });
            await Mailer.SendAsync(conn, companyId, s!, "mfa-code", u.Email!.Trim(), $"Mã xác minh đăng nhập: {code}",
                $"<p>Chào {Mailer.Esc(u.FullName)},</p><p>Mã xác minh đăng nhập phần mềm của bạn là: <b style=\"font-size:20px;letter-spacing:3px\">{code}</b></p>"
                + $"<p>Mã có hiệu lực {minutes} phút. Không chia sẻ mã này cho bất kỳ ai.</p>"
                + "<p>Nếu bạn không đăng nhập, hãy đổi mật khẩu ngay và báo quản trị hệ thống.</p>");
            return Results.Ok(new { message = $"Đã gửi mã tới {MfaRules.MaskEmail(u.Email!)}. Mã có hiệu lực {minutes} phút.", resend_in = MfaRules.EmailResendSeconds });
        });

        // Bắt buộc 2 lớp nhưng chưa cài ứng dụng: tạo bí mật tạm theo thử thách để quét mã QR ngay ở bước đăng nhập.
        api.MapPost("/auth/mfa/enroll", async (Db db, SessionGuard guard, MfaService mfa, MfaChallengeInput i) =>
        {
            await using var conn = await db.OpenAsync();
            var c = await ChallengeAsync(conn, i.Challenge);
            var p = await guard.MfaPolicyAsync(conn);
            if (!p.AllowTotp) throw new ErpException("Chính sách không cho dùng ứng dụng xác thực.");
            var u = await ActiveUserAsync(conn, c.UserId);
            if ((await StateAsync(conn, u.Id)).Enrolled) throw new ErpException("Tài khoản đã cài ứng dụng xác thực.", 409);
            var secret = MfaRules.NewSecret();
            await conn.ExecuteAsync("update mfa_challenges set pending_secret_enc = @s where id = @Id", new { s = mfa.Protect(secret), c.Id });
            return Results.Ok(mfa.EnrollView(secret, u.Username));
        });

        api.MapPost("/auth/mfa/verify", async (HttpContext ctx, Db db, TokenService tokens, SessionGuard guard, MfaService mfa, MfaVerifyInput i) =>
        {
            await using var conn = await db.OpenAsync();
            var c = await ChallengeAsync(conn, i.Challenge);
            var p = await guard.MfaPolicyAsync(conn);
            var policy = await guard.PolicyAsync(conn);
            var u = await ActiveUserAsync(conn, c.UserId);
            var st = await StateAsync(conn, u.Id);
            var code = i.Code ?? "";
            List<string>? recovery = null;
            var ok = false;
            var method = (i.Method ?? "").Trim().ToLowerInvariant();
            switch (method)
            {
                case "totp":
                    ok = p.AllowTotp && await mfa.CheckTotpAsync(conn, u.Id, st, code);
                    break;
                case "email":
                    ok = p.AllowEmail && c.EmailExpiresAt > DateTime.UtcNow && MfaRules.HashEquals(c.EmailCodeHash, new string(code.Where(char.IsDigit).ToArray()));
                    break;
                case "recovery":
                    ok = st.Enrolled && p.AllowTotp && await UseRecoveryAsync(conn, u.Id, code);
                    break;
                case "enroll":
                    if (!st.Enrolled && p.AllowTotp && mfa.Unprotect(c.PendingSecretEnc) is string secret)
                    {
                        var step = MfaRules.MatchStep(secret, code, 0, DateTime.UtcNow);
                        if (step > 0)
                        {
                            recovery = await mfa.EnableTotpAsync(conn, u.Id, secret, step);
                            await Audit.WriteAsync(conn, null, null, u.Id, "mfa_enable", "user", u.Id, "cài khi đăng nhập");
                            ok = true;
                        }
                    }
                    break;
                default:
                    throw new ErpException("Cách xác minh không hợp lệ.");
            }
            var ip = ctx.Connection.RemoteIpAddress?.ToString() ?? "?";
            var ua = ctx.Request.Headers.UserAgent.ToString() is { Length: > 0 } a ? a[..Math.Min(a.Length, 400)] : null;
            if (!ok)
            {
                await conn.ExecuteAsync("update mfa_challenges set attempts = attempts + 1 where id = @Id", new { c.Id });
                // Mã sai cộng vào số lần đăng nhập sai liên tiếp của tài khoản (cùng ngưỡng khoá của chính sách).
                var (count, lockedAt, lockedUntil, locked) = LoginRules.AfterFailure(u.FailedCount, policy, DateTime.UtcNow);
                await conn.ExecuteAsync("update users set failed_count = @count, locked_at = @lockedAt, locked_until = @lockedUntil where id = @Id",
                    new { count, lockedAt, lockedUntil, u.Id });
                await conn.ExecuteAsync("insert into login_failures(username, user_id, reason, ip, user_agent) values (@Username, @Id, 'mfa', @ip, @ua)",
                    new { u.Username, u.Id, ip, ua });
                await Audit.WriteAsync(conn, null, null, u.Id, "login_failed", "auth", null, $"{u.Username} — {ip} — mfa {method}");
                if (locked)
                {
                    await conn.ExecuteAsync("update mfa_challenges set used_at = now() where id = @Id", new { c.Id });
                    await Audit.WriteAsync(conn, null, null, u.Id, "account_locked", "user", u.Id, $"sai {count} lần liên tiếp (gồm mã xác minh)");
                    throw new ErpException(LoginRules.LockedMessage(lockedUntil?.ToLocalTime()), 423);
                }
                var left = MfaRules.MaxAttempts - c.Attempts - 1;
                if (left <= 0) throw new ErpException("Nhập sai quá nhiều lần. Hãy đăng nhập lại.", 410);
                throw new ErpException($"Mã không đúng hoặc đã hết hạn. Còn {left} lần thử.");
            }
            if (await conn.ExecuteAsync("update mfa_challenges set used_at = now() where id = @Id and used_at is null", new { c.Id }) == 0)
                throw new ErpException("Phiên xác minh đã được dùng. Hãy đăng nhập lại.", 410);
            return await SystemEndpoints.IssueSessionAsync(ctx, conn, tokens, guard, policy, u, (c.FirstFactor is "ldap" or "passkey" ? c.FirstFactor + "-mfa-" : "mfa-") + method,
                i.TrustDevice && p.TrustedDays > 0 ? p.TrustedDays : 0, recovery);
        });

        // ---------------- Tự cài đặt (đã đăng nhập) ----------------
        var me = api.MapGroup("/auth/me/mfa").RequireAuthorization();

        me.MapGet("", async (HttpContext ctx, Db db, SessionGuard guard) =>
        {
            await using var conn = await db.OpenAsync();
            var p = await guard.MfaPolicyAsync(conn);
            var u = await conn.QuerySingleAsync<LoginUser>(LoginUser.Select + " where u.id = @id", new { id = ctx.UserId() });
            var st = await StateAsync(conn, u.Id);
            var devices = await conn.QueryAsync("""
                select id, created_at, expires_at, last_used_at, ip, user_agent from mfa_trusted_devices
                where user_id = @id and revoked_at is null and expires_at > now() order by coalesce(last_used_at, created_at) desc
                """, new { id = u.Id });
            var mandatory = MfaRules.Mandatory(p, u.IsAdmin, u.RoleId);
            return Results.Ok(new
            {
                mode = p.Mode, mode_label = MfaRules.ModeLabels[p.Mode], allow_totp = p.AllowTotp, allow_email = p.AllowEmail, trusted_days = p.TrustedDays,
                enrolled = st.Enrolled, enrolled_at = st.TotpEnabledAt, recovery_left = st.RecoveryHashes.Length,
                mandatory, required = MfaRules.Required(p, st.Enrolled, u.IsAdmin, u.RoleId),
                email_masked = MfaRules.IsEmail(u.Email) ? MfaRules.MaskEmail(u.Email!) : null,
                can_disable = st.Enrolled && CanDisable(p, mandatory, u.Email),
                devices,
            });
        });

        me.MapPost("/setup", async (HttpContext ctx, Db db, SessionGuard guard, MfaService mfa) =>
        {
            await using var conn = await db.OpenAsync();
            var p = await guard.MfaPolicyAsync(conn);
            if (p.Mode == MfaRules.ModeOff) throw new ErpException("Quản trị chưa bật xác thực 2 lớp.");
            if (!p.AllowTotp) throw new ErpException("Chính sách không cho dùng ứng dụng xác thực.");
            var id = ctx.UserId();
            if ((await StateAsync(conn, id)).Enrolled) throw new ErpException("Đã cài ứng dụng xác thực. Tắt rồi cài lại nếu đổi điện thoại.", 409);
            var secret = MfaRules.NewSecret();
            await conn.ExecuteAsync("""
                insert into user_mfa(user_id, pending_secret_enc, pending_at) values (@id, @s, now())
                on conflict (user_id) do update set pending_secret_enc = excluded.pending_secret_enc, pending_at = now(), updated_at = now()
                """, new { id, s = mfa.Protect(secret) });
            return Results.Ok(mfa.EnrollView(secret, ctx.User.FindFirst("name")?.Value ?? "user"));
        });

        me.MapPost("/confirm", async (HttpContext ctx, Db db, SessionGuard guard, MfaService mfa, MfaCodeInput i) =>
        {
            await using var conn = await db.OpenAsync();
            var p = await guard.MfaPolicyAsync(conn);
            if (p.Mode == MfaRules.ModeOff || !p.AllowTotp) throw new ErpException("Chính sách không cho dùng ứng dụng xác thực.");
            var id = ctx.UserId();
            var st = await StateAsync(conn, id);
            if (st.Enrolled) throw new ErpException("Đã cài ứng dụng xác thực.", 409);
            if (mfa.Unprotect(st.PendingSecretEnc) is not string secret) throw new ErpException("Chưa tạo mã QR — bấm cài đặt lại.");
            var step = MfaRules.MatchStep(secret, i.Code, 0, DateTime.UtcNow);
            if (step == 0) throw new ErpException("Mã không đúng. Kiểm tra giờ trên điện thoại (tự động) rồi nhập mã đang hiện.");
            var codes = await mfa.EnableTotpAsync(conn, id, secret, step);
            await Audit.WriteAsync(conn, null, null, id, "mfa_enable", "user", id);
            return Results.Ok(new { recovery_codes = codes });
        });

        me.MapPost("/recovery-codes", async (HttpContext ctx, Db db, MfaService mfa, MfaCodeInput i) =>
        {
            await using var conn = await db.OpenAsync();
            var id = ctx.UserId();
            var st = await StateAsync(conn, id);
            if (!st.Enrolled) throw new ErpException("Chưa cài ứng dụng xác thực.");
            if (!await mfa.CheckTotpAsync(conn, id, st, i.Code)) throw new ErpException("Mã từ ứng dụng xác thực không đúng.");
            var codes = await NewRecoveryAsync(conn, id);
            await Audit.WriteAsync(conn, null, null, id, "mfa_recovery_codes", "user", id);
            return Results.Ok(new { recovery_codes = codes });
        });

        me.MapPost("/disable", async (HttpContext ctx, Db db, SessionGuard guard, MfaPasswordInput i) =>
        {
            await using var conn = await db.OpenAsync();
            var p = await guard.MfaPolicyAsync(conn);
            var u = await conn.QuerySingleAsync<LoginUser>(LoginUser.Select + " where u.id = @id", new { id = ctx.UserId() });
            if (!PasswordHasher.Verify(i.Password ?? "", u.PasswordHash)) throw new ErpException("Mật khẩu không đúng.");
            if (!CanDisable(p, MfaRules.Mandatory(p, u.IsAdmin, u.RoleId), u.Email))
                throw new ErpException("Chính sách bắt buộc xác thực 2 lớp với tài khoản này — không tắt được ứng dụng xác thực.");
            await conn.ExecuteAsync("delete from user_mfa where user_id = @Id; update mfa_trusted_devices set revoked_at = now() where user_id = @Id and revoked_at is null", new { u.Id });
            await Audit.WriteAsync(conn, null, null, u.Id, "mfa_disable", "user", u.Id);
            return Results.Ok();
        });

        me.MapPost("/devices/{id:long}/revoke", async (HttpContext ctx, Db db, long id) =>
        {
            await using var conn = await db.OpenAsync();
            var n = await conn.ExecuteAsync("update mfa_trusted_devices set revoked_at = now() where id = @id and user_id = @u and revoked_at is null", new { id, u = ctx.UserId() });
            if (n == 0) throw new ErpException("Thiết bị không còn trong danh sách.", 409);
            return Results.Ok();
        });

        me.MapPost("/devices/revoke-all", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var n = await conn.ExecuteAsync("update mfa_trusted_devices set revoked_at = now() where user_id = @u and revoked_at is null", new { u = ctx.UserId() });
            return Results.Ok(new { revoked = n });
        });

        // ---------------- Quản trị ----------------
        var g = api.MapGroup("/admin/login-security").RequireAuthorization().RequirePerm(Perm.SysAdmin);

        g.MapGet("/mfa-policy", async (SessionGuard guard) => Results.Ok(await guard.MfaPolicyAsync()));

        g.MapPut("/mfa-policy", async (HttpContext ctx, Db db, SessionGuard guard, MfaPolicyInput i) =>
        {
            var p = new MfaPolicy(i.Mode ?? "", (i.RoleIds ?? []).Distinct().Order().ToArray(), i.Admins, i.AllowTotp, i.AllowEmail, i.TrustedDays, i.MailCompanyId);
            var errs = MfaRules.ValidatePolicy(p);
            if (errs.Count > 0) throw new ErpException(string.Join(" ", errs));
            await using var conn = await db.OpenAsync();
            if (p.RoleIds.Length > 0 && await conn.ExecuteScalarAsync<int>("select count(*) from roles where id = any(@ids)", new { ids = p.RoleIds }) != p.RoleIds.Length)
                throw new ErpException("Có vai trò không tồn tại.");
            // Tài khoản bị bắt buộc nhưng không còn cách xác minh nào (chỉ cho email mà không có email) sẽ không đăng nhập được: báo ngay.
            var users = (await conn.QueryAsync<LoginUser>(LoginUser.Select + " where u.is_active")).ToList();
            var enrolled = (await conn.QueryAsync<int>("select user_id from user_mfa where totp_enabled_at is not null")).ToHashSet();
            var stuck = users.Where(u => MfaRules.Required(p, enrolled.Contains(u.Id), u.IsAdmin, u.RoleId)
                                         && MfaRules.Methods(p, enrolled.Contains(u.Id), MfaRules.IsEmail(u.Email), 1).Count == 0
                                         && !(p.AllowTotp && !enrolled.Contains(u.Id))).Select(u => u.Username).ToList();
            if (stuck.Contains(ctx.User.FindFirst("name")?.Value ?? ""))
                throw new ErpException("Chính sách này làm chính bạn không đăng nhập được (tài khoản chưa có email nhận mã). Bổ sung email hoặc cho dùng ứng dụng xác thực.");
            await conn.ExecuteAsync("""
                update login_policy set mfa_mode = @Mode, mfa_role_ids = @RoleIds, mfa_admins = @Admins, mfa_allow_totp = @AllowTotp, mfa_allow_email = @AllowEmail,
                    mfa_trusted_days = @TrustedDays, mfa_mail_company_id = @MailCompanyId, updated_at = now(), updated_by = @by where id = 1
                """, new { p.Mode, p.RoleIds, p.Admins, p.AllowTotp, p.AllowEmail, p.TrustedDays, p.MailCompanyId, by = ctx.UserId() });
            if (p.TrustedDays == 0) await conn.ExecuteAsync("update mfa_trusted_devices set revoked_at = now() where revoked_at is null");
            await Audit.WriteAsync(conn, null, null, ctx.UserId(), "update", "mfa_policy", 1,
                $"{p.Mode}, vai trò [{string.Join(",", p.RoleIds)}], quản trị {p.Admins}, ứng dụng {p.AllowTotp}, email {p.AllowEmail}, ghi nhớ {p.TrustedDays} ngày, thư đơn vị {p.MailCompanyId}");
            guard.InvalidatePolicy();
            return Results.Ok(new { stuck });
        });

        g.MapGet("/mfa/users", async (Db db, SessionGuard guard) =>
        {
            await using var conn = await db.OpenAsync();
            var p = await guard.MfaPolicyAsync(conn);
            var users = await conn.QueryAsync<LoginUser>(LoginUser.Select + " order by u.username");
            var st = (await conn.QueryAsync<(int UserId, DateTime? EnabledAt, int Left)>("""
                select user_id, totp_enabled_at, coalesce(array_length(recovery_hashes, 1), 0) from user_mfa where totp_enabled_at is not null
                """)).ToDictionary(r => r.UserId);
            var dev = (await conn.QueryAsync<(int UserId, int N)>("""
                select user_id, count(*)::int from mfa_trusted_devices where revoked_at is null and expires_at > now() group by user_id
                """)).ToDictionary(r => r.UserId, r => r.N);
            var roles = (await conn.QueryAsync<(int Id, string Name)>("select id, name from roles")).ToDictionary(r => r.Id, r => r.Name);
            return Results.Ok(users.Select(u =>
            {
                var enrolled = st.TryGetValue(u.Id, out var s);
                var hasEmail = MfaRules.IsEmail(u.Email);
                var required = MfaRules.Required(p, enrolled, u.IsAdmin, u.RoleId);
                var methods = MfaRules.Methods(p, enrolled, hasEmail, enrolled ? s.Left : 0);
                return new
                {
                    id = u.Id, username = u.Username, full_name = u.FullName, is_active = u.IsActive, is_admin = u.IsAdmin,
                    role_name = u.RoleId is int r ? roles.GetValueOrDefault(r) : null, has_email = hasEmail,
                    enrolled, enrolled_at = enrolled ? s.EnabledAt : null, recovery_left = enrolled ? s.Left : 0,
                    mandatory = MfaRules.Mandatory(p, u.IsAdmin, u.RoleId), required,
                    no_method = required && methods.Count == 0 && !(p.AllowTotp && !enrolled),
                    devices = dev.GetValueOrDefault(u.Id),
                };
            }));
        });

        // Đặt lại 2 lớp (mất điện thoại): xoá ứng dụng xác thực + mã khôi phục, thu hồi thiết bị tin cậy. Lần đăng nhập sau cài lại (nếu bắt buộc).
        g.MapPost("/mfa/users/{id:int}/reset", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var n = await conn.ExecuteAsync("delete from user_mfa where user_id = @id", new { id });
            var d = await conn.ExecuteAsync("update mfa_trusted_devices set revoked_at = now() where user_id = @id and revoked_at is null", new { id });
            if (n == 0 && d == 0) throw new ErpException("Tài khoản chưa cài xác thực 2 lớp.", 409);
            await Audit.WriteAsync(conn, null, null, ctx.UserId(), "mfa_reset", "user", id, $"thu hồi {d} thiết bị");
            return Results.Ok(new { devices = d });
        });

        g.MapGet("/mfa/devices", async (Db db) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select d.id, d.user_id, u.username, u.full_name, d.created_at, d.expires_at, d.last_used_at, d.ip, d.user_agent
                from mfa_trusted_devices d join users u on u.id = d.user_id
                where d.revoked_at is null and d.expires_at > now() order by coalesce(d.last_used_at, d.created_at) desc limit 5000
                """));
        });

        g.MapPost("/mfa/devices/{id:long}/revoke", async (HttpContext ctx, Db db, long id) =>
        {
            await using var conn = await db.OpenAsync();
            var uid = await conn.ExecuteScalarAsync<int?>("update mfa_trusted_devices set revoked_at = now() where id = @id and revoked_at is null returning user_id", new { id });
            if (uid is null) throw new ErpException("Thiết bị không còn trong danh sách.", 409);
            await Audit.WriteAsync(conn, null, null, ctx.UserId(), "mfa_device_revoke", "user", uid, $"thiết bị {id}");
            return Results.Ok();
        });
    }

    /// <summary>Tắt ứng dụng xác thực được khi chính sách không bắt buộc, hoặc bắt buộc nhưng vẫn còn nhận mã qua email.</summary>
    private static bool CanDisable(MfaPolicy p, bool mandatory, string? email) => !mandatory || (p.AllowEmail && MfaRules.IsEmail(email));
}
