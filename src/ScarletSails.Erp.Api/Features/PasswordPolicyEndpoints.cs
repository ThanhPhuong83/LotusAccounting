using System.Data;
using System.Data.Common;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record PasswordPolicyInput(int MinLength, bool RequireLetter, bool RequireUpper, bool RequireLower, bool RequireDigit, bool RequireSpecial,
    int ExpireDays, int RemindDays, int History, bool BlockCommon, bool ForceChange);
public sealed record PasswordChangeCompleteInput(string Challenge, string NewPassword);
public sealed record RequireChangeInput(bool Require);

/// <summary>
/// Chính sách mật khẩu (184): kiểm mật khẩu mới (quy tắc + không dùng lại), đặt mật khẩu (lưu băm cũ vào lịch sử), bắt đổi mật khẩu khi đăng nhập
/// (thử thách sau khi đã xác thực đủ, chưa cấp phiên), tình trạng hết hạn / không đạt để nhắc.
/// </summary>
public static class PasswordPolicyEndpoints
{
    private static readonly TimeSpan ChallengeFor = TimeSpan.FromMinutes(10);
    private const int MaxAttempts = 5;

    /// <summary>Kiểm mật khẩu mới; lỗi → ErpException gộp các lý do. <paramref name="userId"/> có giá trị thì kiểm dùng lại theo chính sách.</summary>
    internal static async Task EnsureNewAsync(IDbConnection conn, IDbTransaction? tx, PasswordPolicy p, int? userId, string? password, bool mustDiffer)
    {
        var errs = PasswordRules.Check(password, p);
        if (errs.Count == 0 && userId is { } uid && (p.History > 0 || mustDiffer))
        {
            var current = await conn.ExecuteScalarAsync<string?>("select password_hash from users where id = @uid", new { uid }, tx);
            var hashes = new List<string>();
            if (current is not null) hashes.Add(current);
            if (p.History > 1)
                hashes.AddRange(await conn.QueryAsync<string>(
                    "select password_hash from password_history where user_id = @uid order by id desc limit @n", new { uid, n = p.History - 1 }, tx));
            if (hashes.Any(h => PasswordHasher.Verify(password!, h)))
                errs.Add(p.History > 1 ? $"Mật khẩu mới không được trùng {p.History} mật khẩu gần nhất." : "Mật khẩu mới phải khác mật khẩu hiện tại.");
        }
        if (errs.Count > 0) throw new ErpException(string.Join(" ", errs));
    }

    /// <summary>Đặt mật khẩu: lưu băm cũ vào lịch sử (giữ 24 bản), mốc đổi = bây giờ, đạt chính sách (đã kiểm trước khi gọi), cờ phải đổi.</summary>
    internal static async Task SetAsync(IDbConnection conn, IDbTransaction? tx, int userId, string password, bool mustChange)
    {
        await conn.ExecuteAsync("""
            insert into password_history(user_id, password_hash) select id, password_hash from users where id = @userId and password_hash is not null
            """, new { userId }, tx);
        await conn.ExecuteAsync("""
            delete from password_history where user_id = @userId
              and id not in (select id from password_history where user_id = @userId order by id desc limit @keep)
            """, new { userId, keep = PasswordRules.HistoryKeep }, tx);
        await conn.ExecuteAsync("""
            update users set password_hash = @h, password_changed_at = now(), password_policy_ok = true, must_change_password = @mustChange where id = @userId
            """, new { h = PasswordHasher.Hash(password), mustChange, userId }, tx);
    }

    /// <summary>Đã xác thực đủ nhưng tài khoản phải đổi mật khẩu: tạo thử thách, trả cho màn đăng nhập (chưa cấp phiên).</summary>
    internal static async Task<object> StartChangeAsync(DbConnection conn, PasswordPolicy p, LoginUser user, string method, int trustDays,
        List<string>? recoveryCodes, string ip, string? ua)
    {
        var token = MfaRules.NewToken();
        await conn.ExecuteAsync("""
            insert into password_change_challenges(token_hash, user_id, method, trust_days, expires_at, ip, user_agent)
            values (@h, @Id, @method, @trustDays, @exp, @ip, @ua)
            """, new { h = MfaRules.Hash(token), user.Id, method, trustDays, exp = DateTime.UtcNow.Add(ChallengeFor), ip, ua });
        // Mật khẩu (và lớp 2) đã đúng: xoá đếm sai.
        await conn.ExecuteAsync("update users set failed_count = 0, locked_at = null, locked_until = null where id = @Id", new { user.Id });
        await Audit.WriteAsync(conn, null, null, user.Id, "login_password_change_required", "auth", null, $"{user.Username} — {ip}");
        return new
        {
            password_change = new
            {
                challenge = token, reason = "must_change", rules = PasswordRules.Describe(p), policy = PolicyView(p),
                recovery_codes = recoveryCodes,   // vừa cài ứng dụng xác thực ở bước trước: vẫn phải hiện mã khôi phục
            },
        };
    }

    private static object PolicyView(PasswordPolicy p) => new
    {
        min_length = p.MinLength, require_letter = p.RequireLetter, require_upper = p.RequireUpper, require_lower = p.RequireLower,
        require_digit = p.RequireDigit, require_special = p.RequireSpecial, expire_days = p.ExpireDays, remind_days = p.RemindDays,
        history = p.History, block_common = p.BlockCommon, force_change = p.ForceChange, max_length = PasswordRules.MaxLength,
    };

    private sealed class ChallengeRow
    {
        public long Id { get; set; }
        public int UserId { get; set; }
        public string Method { get; set; } = "";
        public int TrustDays { get; set; }
        public DateTime ExpiresAt { get; set; }
        public int Attempts { get; set; }
        public DateTime? UsedAt { get; set; }
    }

    public static void Map(RouteGroupBuilder api)
    {
        // Bước đặt mật khẩu mới khi đăng nhập (không cần phiên — mã thử thách thay phiên).
        api.MapPost("/auth/password-change/complete", async (HttpContext ctx, Db db, TokenService tokens, SessionGuard guard, PasswordChangeCompleteInput input) =>
        {
            await using var conn = await db.OpenAsync();
            var c = await conn.QuerySingleOrDefaultAsync<ChallengeRow>("""
                select id as "Id", user_id as "UserId", method as "Method", trust_days as "TrustDays", expires_at as "ExpiresAt",
                       attempts as "Attempts", used_at as "UsedAt"
                from password_change_challenges where token_hash = @h
                """, new { h = MfaRules.Hash(input.Challenge ?? "") });
            if (c is null || c.UsedAt is not null || c.ExpiresAt <= DateTime.UtcNow || c.Attempts >= MaxAttempts)
                throw new ErpException("Phiên đặt mật khẩu mới đã hết hạn. Vui lòng đăng nhập lại.", 410);
            var user = await conn.QuerySingleOrDefaultAsync<LoginUser>(LoginUser.Select + " where u.id = @id", new { id = c.UserId })
                ?? throw new ErpException("Phiên đặt mật khẩu mới đã hết hạn. Vui lòng đăng nhập lại.", 410);
            if (!user.IsActive) throw new ErpException("Tài khoản đã bị khoá.", 403);
            if (LoginRules.IsLocked(user.LockedAt, user.LockedUntil, DateTime.UtcNow))
                throw new ErpException(LoginRules.LockedMessage(user.LockedUntil?.ToLocalTime()), 423);
            var p = await guard.PasswordPolicyAsync(conn);
            try
            {
                await EnsureNewAsync(conn, null, p, user.Id, input.NewPassword, mustDiffer: true);
            }
            catch (ErpException)
            {
                await conn.ExecuteAsync("update password_change_challenges set attempts = attempts + 1 where id = @Id", new { c.Id });
                throw;
            }
            if (await conn.ExecuteAsync("update password_change_challenges set used_at = now() where id = @Id and used_at is null", new { c.Id }) == 0)
                throw new ErpException("Phiên đặt mật khẩu mới đã hết hạn. Vui lòng đăng nhập lại.", 410);
            await SetAsync(conn, null, user.Id, input.NewPassword, mustChange: false);
            await Audit.WriteAsync(conn, null, null, user.Id, "change_password", "user", user.Id, "bắt buộc khi đăng nhập");
            user.MustChangePassword = false;
            var policy = await guard.PolicyAsync(conn);
            return await SystemEndpoints.IssueSessionAsync(ctx, conn, tokens, guard, policy, user, c.Method, c.TrustDays, null);
        });

        var auth = api.MapGroup("").RequireAuthorization();

        // Tình trạng mật khẩu của tôi + quy tắc (hộp đổi mật khẩu, thanh nhắc).
        auth.MapGet("/auth/me/password", async (HttpContext ctx, Db db, SessionGuard guard) =>
        {
            await using var conn = await db.OpenAsync();
            var p = await guard.PasswordPolicyAsync(conn);
            var u = await conn.QuerySingleAsync("select password_changed_at, must_change_password, password_policy_ok from users where id = @id",
                new { id = ctx.UserId() });
            var st = PasswordRules.Status((DateTime)u.password_changed_at, (bool)u.must_change_password, (bool?)u.password_policy_ok, p, DateTime.UtcNow);
            // Phiên đăng nhập bằng thư mục công ty (LDAP, 189) / SSO: mật khẩu do hệ thống ngoài quản lý — không nhắc đổi mật khẩu ERP.
            var method = ctx.Sid() is Guid sid ? await conn.ExecuteScalarAsync<string?>("select method from login_sessions where sid = @sid", new { sid }) : null;
            var external = method is not null && (method.StartsWith("ldap") || method.StartsWith("sso")) ? method.Split('-')[0] : null;
            return Results.Ok(new
            {
                status = external is null ? st.Status : "ok", status_label = PasswordRules.StatusLabels[external is null ? st.Status : "ok"],
                message = external is null ? PasswordRules.Message(st) : null, external,
                changed_at = (DateTime)u.password_changed_at, expires_at = st.ExpiresAt, days_left = st.DaysLeft,
                rules = PasswordRules.Describe(p), policy = PolicyView(p),
            });
        });

        var g = api.MapGroup("/admin/login-security").RequireAuthorization().RequirePerm(Perm.SysAdmin);

        g.MapGet("/password-policy", async (SessionGuard guard) =>
        {
            var p = await guard.PasswordPolicyAsync();
            return Results.Ok(new { policy = PolicyView(p), rules = PasswordRules.Describe(p), common_count = PasswordRules.CommonCount });
        });

        g.MapPut("/password-policy", async (HttpContext ctx, Db db, SessionGuard guard, PasswordPolicyInput i) =>
        {
            var p = new PasswordPolicy
            {
                MinLength = i.MinLength, RequireLetter = i.RequireLetter, RequireUpper = i.RequireUpper, RequireLower = i.RequireLower,
                RequireDigit = i.RequireDigit, RequireSpecial = i.RequireSpecial, ExpireDays = i.ExpireDays, RemindDays = i.RemindDays,
                History = i.History, BlockCommon = i.BlockCommon, ForceChange = i.ForceChange,
            };
            var errs = PasswordRules.ValidatePolicy(p);
            if (errs.Count > 0) throw new ErpException(string.Join(" ", errs));
            await using var conn = await db.OpenAsync();
            await conn.ExecuteAsync("""
                update login_policy set pw_min_length = @MinLength, pw_require_letter = @RequireLetter, pw_require_upper = @RequireUpper,
                    pw_require_lower = @RequireLower, pw_require_digit = @RequireDigit, pw_require_special = @RequireSpecial, pw_expire_days = @ExpireDays,
                    pw_remind_days = @RemindDays, pw_history = @History, pw_block_common = @BlockCommon, pw_force_change = @ForceChange,
                    updated_at = now(), updated_by = @by
                where id = 1
                """, new { p.MinLength, p.RequireLetter, p.RequireUpper, p.RequireLower, p.RequireDigit, p.RequireSpecial, p.ExpireDays, p.RemindDays,
                    p.History, p.BlockCommon, p.ForceChange, by = ctx.UserId() });
            await Audit.WriteAsync(conn, null, null, ctx.UserId(), "update", "password_policy", 1,
                $"{PasswordRules.Describe(p)} Nhắc trước {p.RemindDays} ngày. Bắt đổi khi quản trị đặt: {(p.ForceChange ? "có" : "không")}.");
            guard.InvalidatePolicy();
            return Results.Ok(new { rules = PasswordRules.Describe(p) });
        });

        // Tình trạng mật khẩu từng tài khoản (hết hạn / sắp hết hạn / không đạt / phải đổi).
        g.MapGet("/password/users", async (Db db, SessionGuard guard) =>
        {
            await using var conn = await db.OpenAsync();
            var p = await guard.PasswordPolicyAsync(conn);
            var now = DateTime.UtcNow;
            var rows = await conn.QueryAsync("""
                select u.id, u.username, u.full_name, u.is_admin, u.is_active, r.name as role_name, u.password_changed_at, u.must_change_password,
                       u.password_policy_ok, u.last_login_at
                from users u left join roles r on r.id = u.role_id order by u.username
                """);
            return Results.Ok(rows.Select(r =>
            {
                var st = PasswordRules.Status((DateTime)r.password_changed_at, (bool)r.must_change_password, (bool?)r.password_policy_ok, p, now);
                return new
                {
                    id = (int)r.id, username = (string)r.username, full_name = (string?)r.full_name, is_admin = (bool)r.is_admin, is_active = (bool)r.is_active,
                    role_name = (string?)r.role_name, changed_at = (DateTime)r.password_changed_at, must_change = (bool)r.must_change_password,
                    policy_ok = (bool?)r.password_policy_ok, last_login_at = (DateTime?)r.last_login_at,
                    status = st.Status, status_label = PasswordRules.StatusLabels[st.Status], expires_at = st.ExpiresAt, days_left = st.DaysLeft,
                };
            }));
        });

        // Yêu cầu đổi mật khẩu ở lần đăng nhập tới (hoặc bỏ yêu cầu). Không kết thúc phiên đang dùng.
        g.MapPost("/password/users/{id:int}/require-change", async (HttpContext ctx, Db db, int id, RequireChangeInput input) =>
        {
            await using var conn = await db.OpenAsync();
            var n = await conn.ExecuteAsync("update users set must_change_password = @r where id = @id", new { r = input.Require, id });
            if (n == 0) throw new ErpException("Không tìm thấy người dùng.", 404);
            await Audit.WriteAsync(conn, null, null, ctx.UserId(), input.Require ? "require_password_change" : "cancel_password_change", "user", id);
            return Results.Ok();
        });
    }
}
