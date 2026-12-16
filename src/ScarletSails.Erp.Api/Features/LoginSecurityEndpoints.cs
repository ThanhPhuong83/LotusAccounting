using System.Collections.Concurrent;
using System.Data;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record LoginPolicyInput(bool SingleSession, int SessionHours, int IdleMinutes, int MaxFailed, int LockMinutes, int HistoryDays,
    bool NewDeviceAlert = false, int? DeviceAlertCompanyId = null);

public sealed record SessionCheck(string? Reason, bool Admin, string[] Perms);

/// <summary>
/// Kiểm phiên đăng nhập ở mọi yêu cầu (181): token mang sid; phiên đã đăng xuất / bị thu hồi / hết hạn / không thao tác quá giới hạn / tài khoản ngừng
/// hoạt động thì trả lý do. Kết quả giữ 15 giây cho mỗi sid (thu hồi trên máy chủ này xoá ngay khỏi bộ nhớ đệm); cập nhật last_seen_at tối đa mỗi phút.
/// </summary>
public sealed class SessionGuard(Db db)
{
    private static readonly TimeSpan CacheFor = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan TouchEvery = TimeSpan.FromSeconds(60);
    /// <summary>Web gắn tiêu đề này cho lượt tự hỏi định kỳ (chuông thông báo…): không tính là người dùng thao tác.</summary>
    public const string BackgroundHeader = "X-Background";

    private readonly ConcurrentDictionary<Guid, (DateTime At, SessionCheck Result, bool Background)> _cache = new();
    private (LoginPolicy Policy, DateTime At)? _policy;

    public async Task<LoginPolicy> PolicyAsync(IDbConnection? conn = null)
    {
        if (_policy is { } p && DateTime.UtcNow - p.At < CacheFor) return p.Policy;
        var own = conn is null;
        var c = conn ?? await db.OpenAsync();
        try
        {
            var row = await c.QuerySingleOrDefaultAsync<LoginPolicy>("""
                select single_session as "SingleSession", session_hours as "SessionHours", idle_minutes as "IdleMinutes", max_failed as "MaxFailed",
                       lock_minutes as "LockMinutes", history_days as "HistoryDays",
                       new_device_alert as "NewDeviceAlert", device_alert_company_id as "DeviceAlertCompanyId"
                from login_policy where id = 1
                """) ?? LoginPolicy.Default;
            _policy = (row, DateTime.UtcNow);
            return row;
        }
        finally
        {
            if (own) c.Dispose();
        }
    }

    private (MfaPolicy Policy, DateTime At)? _mfa;

    /// <summary>Chính sách xác thực 2 lớp (182), giữ 15 giây như chính sách đăng nhập.</summary>
    public async Task<MfaPolicy> MfaPolicyAsync(IDbConnection? conn = null)
    {
        if (_mfa is { } p && DateTime.UtcNow - p.At < CacheFor) return p.Policy;
        var own = conn is null;
        var c = conn ?? await db.OpenAsync();
        try
        {
            // Dapper không dựng record có tham số int[] / int? theo kiểu cột — đọc dynamic rồi dựng.
            var r = await c.QuerySingleOrDefaultAsync("""
                select mfa_mode, mfa_role_ids, mfa_admins, mfa_allow_totp, mfa_allow_email, mfa_trusted_days, mfa_mail_company_id from login_policy where id = 1
                """);
            var row = r is null ? MfaPolicy.Default : new MfaPolicy((string)r.mfa_mode, (int[])r.mfa_role_ids, (bool)r.mfa_admins, (bool)r.mfa_allow_totp,
                (bool)r.mfa_allow_email, (int)r.mfa_trusted_days, (int?)r.mfa_mail_company_id);
            _mfa = (row, DateTime.UtcNow);
            return row;
        }
        finally
        {
            if (own) c.Dispose();
        }
    }

    private (PasswordPolicy Policy, DateTime At)? _pw;

    /// <summary>Chính sách mật khẩu (184), giữ 15 giây như chính sách đăng nhập.</summary>
    public async Task<PasswordPolicy> PasswordPolicyAsync(IDbConnection? conn = null)
    {
        if (_pw is { } p && DateTime.UtcNow - p.At < CacheFor) return p.Policy;
        var own = conn is null;
        var c = conn ?? await db.OpenAsync();
        try
        {
            var row = await c.QuerySingleOrDefaultAsync<PasswordPolicy>($"select {PasswordPolicy.SelectColumns} from login_policy where id = 1")
                ?? PasswordPolicy.Default;
            _pw = (row, DateTime.UtcNow);
            return row;
        }
        finally
        {
            if (own) c.Dispose();
        }
    }

    public void InvalidatePolicy() { _policy = null; _mfa = null; _pw = null; }
    public void Invalidate(Guid sid) => _cache.TryRemove(sid, out _);
    public void InvalidateAll() => _cache.Clear();

    /// <summary>Reason null = phiên dùng được (kèm quyền hiện hành của người dùng — đổi vai trò / quyền có hiệu lực không cần đăng nhập lại); ngược lại lý do kết thúc (khoá của <see cref="LoginRules.ReasonLabels"/>).</summary>
    /// <param name="background">Lượt tự hỏi định kỳ của trang web: vẫn kiểm phiên nhưng không gia hạn "lần thao tác cuối".</param>
    public async Task<SessionCheck> CheckAsync(Guid sid, bool background = false)
    {
        var now = DateTime.UtcNow;
        if (_cache.TryGetValue(sid, out var hit) && now - hit.At < CacheFor && (background || !hit.Background)) return hit.Result;
        await using var conn = await db.OpenAsync();
        var policy = await PolicyAsync(conn);
        var s = await conn.QuerySingleOrDefaultAsync<LoginSessionState>("""
            select s.last_seen_at as "LastSeenAt", s.expires_at as "ExpiresAt", s.logout_at as "LogoutAt", s.revoked_at as "RevokedAt",
                   s.revoked_reason as "RevokedReason", u.is_active as "UserActive"
            from login_sessions s join users u on u.id = s.user_id where s.sid = @sid
            """, new { sid });
        var reason = s is null ? "expired" : LoginRules.EndReason(s, policy, now);
        if (reason == "idle")
            await conn.ExecuteAsync("""
                update login_sessions set revoked_at = now(), revoked_reason = 'idle' where sid = @sid and revoked_at is null and logout_at is null
                """, new { sid });
        else if (reason is null && !background && now - s!.LastSeenAt > TouchEvery)
            await conn.ExecuteAsync("update login_sessions set last_seen_at = now() where sid = @sid", new { sid });
        var (admin, perms) = reason is null
            ? await conn.QuerySingleAsync<(bool, string[]?)>("select u.is_admin, r.permissions from login_sessions s join users u on u.id = s.user_id left join roles r on r.id = u.role_id where s.sid = @sid", new { sid })
            : (false, null);
        var result = new SessionCheck(reason, admin, admin ? Perm.All : perms ?? []);
        _cache[sid] = (now, result, background);
        return result;
    }

    /// <summary>Kết thúc một phiên (vd truy cập từ IP ngoài dải — 188).</summary>
    public async Task RevokeSidAsync(Guid sid, string reason)
    {
        await using var conn = await db.OpenAsync();
        var user = await conn.ExecuteScalarAsync<int?>("""
            update login_sessions set revoked_at = now(), revoked_reason = @reason where sid = @sid and revoked_at is null and logout_at is null returning user_id
            """, new { sid, reason });
        Invalidate(sid);
        if (user is int u) await Audit.WriteAsync(conn, null, null, u, "session_revoked", "auth", u, reason);
    }

    /// <summary>Kết thúc mọi phiên còn hiệu lực của tài khoản (trừ phiên <paramref name="exceptSid"/>). Trả số phiên đã kết thúc.</summary>
    public async Task<int> RevokeUserAsync(IDbConnection conn, IDbTransaction? tx, int userId, string reason, int? byUserId, Guid? exceptSid = null)
    {
        var n = await conn.ExecuteAsync("""
            update login_sessions set revoked_at = now(), revoked_reason = @reason, revoked_by = @byUserId
            where user_id = @userId and logout_at is null and revoked_at is null and expires_at > now() and sid <> coalesce(@exceptSid, '00000000-0000-0000-0000-000000000000'::uuid)
            """, new { userId, reason, byUserId, exceptSid }, tx);
        InvalidateAll();
        return n;
    }
}

/// <summary>Quản trị phiên đăng nhập (181): đang hoạt động, lịch sử, đăng nhập sai, tài khoản bị khoá, chính sách.</summary>
public static class LoginSecurityEndpoints
{
    private const int MaxRows = 5000;

    public static Guid? Sid(this HttpContext ctx) => Guid.TryParse(ctx.User.FindFirst("sid")?.Value, out var g) ? g : null;

    private const string SessionCols = """
        s.id, s.user_id, u.username, u.full_name, s.method, s.login_at, s.last_seen_at, s.expires_at, s.logout_at, s.revoked_at, s.revoked_reason,
        rb.username as revoked_by_name, s.ip, s.user_agent
        """;

    private static object SessionView(dynamic r, LoginPolicy p, DateTime now, Guid? currentSid = null)
    {
        var state = new LoginSessionState((DateTime)r.last_seen_at, (DateTime)r.expires_at, (DateTime?)r.logout_at, (DateTime?)r.revoked_at,
            (string?)r.revoked_reason, (bool)r.user_active);
        var end = LoginRules.EndReason(state, p, now);
        return new
        {
            id = (long)r.id, user_id = (int)r.user_id, username = (string)r.username, full_name = (string?)r.full_name, method = (string)r.method,
            login_at = (DateTime)r.login_at, last_seen_at = (DateTime)r.last_seen_at, expires_at = (DateTime)r.expires_at,
            ended_at = (DateTime?)r.logout_at ?? (DateTime?)r.revoked_at ?? (end is "expired" ? (DateTime?)r.expires_at : null),
            active = end is null, online = end is null && now - state.LastSeenAt <= LoginRules.OnlineWindow,
            end_reason = end, end_label = end is null ? null : LoginRules.ReasonLabels.GetValueOrDefault(end, end),
            revoked_by_name = (string?)r.revoked_by_name, ip = (string?)r.ip, user_agent = (string?)r.user_agent,
            current = currentSid is not null && (Guid)r.sid == currentSid,
        };
    }

    public static void Map(RouteGroupBuilder api)
    {
        var auth = api.MapGroup("").RequireAuthorization();

        // Đăng xuất: kết thúc phiên hiện tại.
        // Phiên đăng nhập SSO với nhà cung cấp bật "đăng xuất cả nhà cung cấp" (214) → trả địa chỉ đăng xuất của nhà cung cấp để trình duyệt chuyển tới.
        auth.MapPost("/auth/logout", async (HttpContext ctx, Db db, SessionGuard guard, SsoService sso) =>
        {
            if (ctx.Sid() is not Guid sid) return Results.Ok(new { logout_url = (string?)null });
            await using var conn = await db.OpenAsync();
            var pid = await conn.ExecuteScalarAsync<int?>(
                "update login_sessions set logout_at = now() where sid = @sid and logout_at is null returning sso_provider_id", new { sid });
            await Audit.WriteAsync(conn, null, null, ctx.UserId(), "logout", "auth", null);
            guard.Invalidate(sid);
            string? url = null;
            if (pid is int p && await SsoService.ProviderAsync(conn, p) is { Enabled: true, EndSession: true } prov)
                url = await sso.EndSessionUrlAsync(prov, sso.PostLogoutUri(ctx));
            return Results.Ok(new { logout_url = url });
        });

        // Phiên của chính mình + kết thúc các phiên khác.
        auth.MapGet("/auth/me/sessions", async (HttpContext ctx, Db db, SessionGuard guard) =>
        {
            await using var conn = await db.OpenAsync();
            var p = await guard.PolicyAsync(conn);
            var rows = await conn.QueryAsync($"""
                select {SessionCols}, s.sid, u.is_active as user_active from login_sessions s join users u on u.id = s.user_id
                left join users rb on rb.id = s.revoked_by
                where s.user_id = @id and s.login_at >= now() - interval '30 days' order by s.login_at desc limit 50
                """, new { id = ctx.UserId() });
            var now = DateTime.UtcNow;
            return Results.Ok(rows.Select(r => SessionView(r, p, now, ctx.Sid())));
        });

        auth.MapPost("/auth/me/sessions/revoke-others", async (HttpContext ctx, Db db, SessionGuard guard) =>
        {
            await using var conn = await db.OpenAsync();
            var n = await guard.RevokeUserAsync(conn, null, ctx.UserId(), "self", ctx.UserId(), ctx.Sid());
            await Audit.WriteAsync(conn, null, null, ctx.UserId(), "revoke_sessions", "auth", ctx.UserId(), $"self: {n}");
            return Results.Ok(new { revoked = n });
        });

        var g = api.MapGroup("/admin/login-security").RequireAuthorization().RequirePerm(Perm.SysAdmin);

        g.MapGet("/policy", async (SessionGuard guard) => Results.Ok(await guard.PolicyAsync()));
        IpAccessEndpoints.Map(g);
        ScrapeGuardEndpoints.Map(g);
        LdapEndpoints.Map(g);
        SsoEndpoints.Map(g);
        PasskeyEndpoints.MapAdmin(g);

        g.MapPut("/policy", async (HttpContext ctx, Db db, SessionGuard guard, LoginPolicyInput i) =>
        {
            var p = new LoginPolicy(i.SingleSession, i.SessionHours, i.IdleMinutes, i.MaxFailed, i.LockMinutes, i.HistoryDays, i.NewDeviceAlert, i.DeviceAlertCompanyId);
            var errs = LoginRules.ValidatePolicy(p);
            if (errs.Count > 0) throw new ErpException(string.Join(" ", errs));
            await using var conn = await db.OpenAsync();
            await conn.ExecuteAsync("""
                update login_policy set single_session = @SingleSession, session_hours = @SessionHours, idle_minutes = @IdleMinutes, max_failed = @MaxFailed,
                    lock_minutes = @LockMinutes, history_days = @HistoryDays, new_device_alert = @NewDeviceAlert, device_alert_company_id = @DeviceAlertCompanyId,
                    updated_at = now(), updated_by = @by where id = 1
                """, new { p.SingleSession, p.SessionHours, p.IdleMinutes, p.MaxFailed, p.LockMinutes, p.HistoryDays, p.NewDeviceAlert, p.DeviceAlertCompanyId, by = ctx.UserId() });
            await Audit.WriteAsync(conn, null, null, ctx.UserId(), "update", "login_policy", 1,
                $"một phiên {p.SingleSession}, {p.SessionHours} giờ, không thao tác {p.IdleMinutes} phút, sai {p.MaxFailed} lần khoá {p.LockMinutes} phút, giữ {p.HistoryDays} ngày, báo thiết bị mới {p.NewDeviceAlert} (thư đơn vị {p.DeviceAlertCompanyId})");
            guard.InvalidatePolicy();
            guard.InvalidateAll();
            return Results.Ok();
        });

        // Phiên còn hiệu lực (online = có thao tác trong 3 phút).
        g.MapGet("/sessions", async (HttpContext ctx, Db db, SessionGuard guard) =>
        {
            await using var conn = await db.OpenAsync();
            var p = await guard.PolicyAsync(conn);
            var rows = await conn.QueryAsync($"""
                select {SessionCols}, s.sid, u.is_active as user_active from login_sessions s join users u on u.id = s.user_id
                left join users rb on rb.id = s.revoked_by
                where s.logout_at is null and s.revoked_at is null and s.expires_at > now() and u.is_active
                order by s.last_seen_at desc limit {MaxRows}
                """);
            var now = DateTime.UtcNow;
            var list = rows.Select(r => SessionView(r, p, now, ctx.Sid())).Where(v => ((dynamic)v).active).ToList();
            return RowLimit.Ok(ctx, list, MaxRows);
        });

        g.MapGet("/history", async (HttpContext ctx, Db db, SessionGuard guard, DateTime from, DateTime to, int? userId) =>
        {
            if (to < from) throw new ErpException("Đến ngày phải sau từ ngày.");
            await using var conn = await db.OpenAsync();
            var p = await guard.PolicyAsync(conn);
            var rows = await conn.QueryAsync($"""
                select {SessionCols}, s.sid, u.is_active as user_active from login_sessions s join users u on u.id = s.user_id
                left join users rb on rb.id = s.revoked_by
                where s.login_at >= @from::date and s.login_at < (@to::date + 1) and (@userId::int is null or s.user_id = @userId)
                order by s.login_at desc limit {MaxRows}
                """, new { from = from.Date, to = to.Date, userId });
            var now = DateTime.UtcNow;
            return RowLimit.Ok(ctx, rows.Select(r => SessionView(r, p, now, ctx.Sid())).ToList(), MaxRows);
        });

        g.MapGet("/failures", async (HttpContext ctx, Db db, DateTime from, DateTime to) =>
        {
            if (to < from) throw new ErpException("Đến ngày phải sau từ ngày.");
            await using var conn = await db.OpenAsync();
            var rows = (await conn.QueryAsync<(long Id, DateTime At, string Username, int? UserId, string? FullName, string Reason, string? Ip, string? UserAgent)>($"""
                select f.id, f.at, f.username, f.user_id, u.full_name, f.reason, f.ip, f.user_agent
                from login_failures f left join users u on u.id = f.user_id
                where f.at >= @from::date and f.at < (@to::date + 1) order by f.at desc limit {MaxRows}
                """, new { from = from.Date, to = to.Date })).Select(r => new
            {
                id = r.Id, at = r.At, username = r.Username, user_id = r.UserId, full_name = r.FullName, reason = r.Reason,
                reason_label = LoginRules.FailureLabels.GetValueOrDefault(r.Reason, r.Reason), ip = r.Ip, user_agent = r.UserAgent,
            }).ToList();
            return RowLimit.Ok(ctx, rows, MaxRows);
        });

        g.MapGet("/locked", async (Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var rows = await conn.QueryAsync<(int Id, string Username, string FullName, int FailedCount, DateTime LockedAt, DateTime? LockedUntil)>("""
                select id, username, full_name, failed_count, locked_at, locked_until from users
                where locked_at is not null and (locked_until is null or locked_until > now()) order by locked_at desc
                """);
            return Results.Ok(rows.Select(r => new
            {
                id = r.Id, username = r.Username, full_name = r.FullName, failed_count = r.FailedCount, locked_at = r.LockedAt, locked_until = r.LockedUntil,
            }));
        });

        g.MapPost("/sessions/{id:long}/revoke", async (HttpContext ctx, Db db, SessionGuard guard, long id) =>
        {
            await using var conn = await db.OpenAsync();
            var row = await conn.QueryFirstOrDefaultAsync<(Guid Sid, int UserId)>("""
                update login_sessions set revoked_at = now(), revoked_reason = 'admin', revoked_by = @by
                where id = @id and logout_at is null and revoked_at is null returning sid, user_id
                """, new { id, by = ctx.UserId() });
            if (row.Sid == Guid.Empty) throw new ErpException("Phiên đã kết thúc hoặc không tồn tại.", 409);
            guard.Invalidate(row.Sid);
            await Audit.WriteAsync(conn, null, null, ctx.UserId(), "revoke_session", "auth", row.UserId, $"phiên {id}");
            return Results.Ok();
        });

        g.MapPost("/users/{id:int}/revoke", async (HttpContext ctx, Db db, SessionGuard guard, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var n = await guard.RevokeUserAsync(conn, null, id, "admin", ctx.UserId(), id == ctx.UserId() ? ctx.Sid() : null);
            await Audit.WriteAsync(conn, null, null, ctx.UserId(), "revoke_sessions", "auth", id, $"{n} phiên");
            return Results.Ok(new { revoked = n });
        });

        g.MapPost("/users/{id:int}/unlock", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var n = await conn.ExecuteAsync("update users set failed_count = 0, locked_at = null, locked_until = null where id = @id and locked_at is not null", new { id });
            if (n == 0) throw new ErpException("Tài khoản không bị khoá.", 409);
            await Audit.WriteAsync(conn, null, null, ctx.UserId(), "unlock", "user", id);
            return Results.Ok();
        });
    }

    private static DateTime _lastPurge = DateTime.MinValue;

    /// <summary>Xoá lịch sử phiên đã kết thúc / đăng nhập sai / thiết bị lâu không dùng quá <c>history_days</c> (tối đa mỗi giờ một lần, gọi khi đăng nhập).</summary>
    public static async Task PurgeAsync(IDbConnection conn, LoginPolicy p)
    {
        if (DateTime.UtcNow - _lastPurge < TimeSpan.FromHours(1)) return;
        _lastPurge = DateTime.UtcNow;
        await conn.ExecuteAsync("""
            delete from login_failures where at < now() - make_interval(days => @d);
            delete from login_sessions where login_at < now() - make_interval(days => @d) and (logout_at is not null or revoked_at is not null or expires_at < now());
            delete from mfa_challenges where expires_at < now() - interval '1 day';
            delete from password_change_challenges where expires_at < now() - interval '1 day';
            delete from mfa_trusted_devices where (revoked_at is not null or expires_at < now()) and created_at < now() - make_interval(days => @d);
            delete from login_devices where last_at < now() - make_interval(days => @d);
            delete from passkey_challenges where expires_at < now() - interval '1 hour';
            """, new { d = p.HistoryDays });
    }
}
