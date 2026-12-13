using System.Data;
using Dapper;
using Microsoft.AspNetCore.DataProtection;
using Novell.Directory.Ldap;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record LdapSettingsInput(bool Enabled, string? Host, int? Port, bool UseSsl, string? BindDn, string? BindPassword, bool ClearBindPassword,
    string? BaseDn, string? UserFilter, string? UsernameAttr, string? EmailAttr, string? MatchBy, bool AllowLocalFallback);
public sealed record LdapTestInput(string? Username);

public enum LdapOutcome { Fallback, Ok, InvalidPassword, NotLinked, Disabled, Unreachable }

/// <param name="UserId">Tài khoản ERP khớp (nếu có).</param>
public sealed record LdapLoginResult(LdapOutcome Outcome, int? UserId = null, string? Message = null);

/// <summary>
/// Đăng nhập LDAP / AD (189), thư viện Novell.Directory.Ldap (C# thuần, chạy Linux). Bind tài khoản dịch vụ → tìm người theo bộ lọc → khớp tài khoản ERP →
/// (kiểm khoá ERP trước, để không đẩy tài khoản AD tới ngưỡng khoá) → bind bằng DN + mật khẩu người dùng.
/// Không có trên thư mục (hoặc trùng 2) → Fallback: dùng mật khẩu ERP. Máy chủ không trả lời → Fallback nếu cấu hình cho phép, không thì Unreachable.
/// </summary>
public sealed class LdapService(IDataProtectionProvider dp, ILogger<LdapService> log)
{
    private readonly IDataProtector _protector = dp.CreateProtector("ScarletSails.Erp.Ldap.v1");
    private const int TimeoutMs = 8000;

    public static async Task<LdapSettings> SettingsAsync(IDbConnection conn)
        => await conn.QuerySingleOrDefaultAsync<LdapSettings>($"select {LdapSettings.Columns} from ldap_settings where id = 1") ?? new LdapSettings();

    public string Protect(string plain) => _protector.Protect(plain);

    private string? BindPassword(LdapSettings s)
    {
        if (string.IsNullOrEmpty(s.BindPasswordEnc)) return null;
        try { return _protector.Unprotect(s.BindPasswordEnc); }
        catch (System.Security.Cryptography.CryptographicException) { return null; }
    }

    /// <summary>Kết nối + bind tài khoản dịch vụ (không có Bind DN = bind ẩn danh).</summary>
    private async Task<LdapConnection> ConnectAsync(LdapSettings s)
    {
        var opts = new LdapConnectionOptions();
        if (s.UseSsl) opts = opts.UseSsl();
        var conn = new LdapConnection(opts) { ConnectionTimeout = TimeoutMs };
        try
        {
            await conn.ConnectAsync(s.Host, s.Port);
            if (!string.IsNullOrWhiteSpace(s.BindDn)) await conn.BindAsync(s.BindDn, BindPassword(s) ?? "");
            return conn;
        }
        catch
        {
            conn.Dispose();
            throw;
        }
    }

    private static string? Attr(LdapEntry e, string name)
    {
        // Tên thuộc tính không phân biệt hoa thường (RFC 4512).
        var set = e.GetAttributeSet();
        if (set.TryGetValue(name, out var a)) return a.StringValue;
        foreach (LdapAttribute attr in set)
            if (string.Equals(attr.Name, name, StringComparison.OrdinalIgnoreCase)) return attr.StringValue;
        return null;
    }

    private static async Task<List<DirUser>> SearchAsync(LdapConnection conn, LdapSettings s, string filter, int max)
    {
        var res = await conn.SearchAsync(s.BaseDn, LdapConnection.ScopeSub, filter, ["cn", "displayName", s.UAttr, s.EAttr, "userAccountControl"], false,
            new LdapSearchConstraints { MaxResults = max, ServerTimeLimit = 10, TimeLimit = 10000 });
        var list = new List<DirUser>();
        while (await res.HasMoreAsync())
        {
            try
            {
                var e = await res.NextAsync();
                list.Add(new DirUser(e.Dn, Attr(e, s.UAttr), Attr(e, s.EAttr), Attr(e, "displayName") ?? Attr(e, "cn"), LdapRules.IsDisabled(Attr(e, "userAccountControl"))));
            }
            catch (LdapReferralException) { }
            catch (LdapException ex) when (ex.ResultCode == LdapException.SizeLimitExceeded) { break; }
        }
        return list;
    }

    /// <summary>Tài khoản ERP khớp người trên thư mục — đúng một tài khoản; trùng hoặc không có → null (không đoán).</summary>
    public static async Task<int?> MatchAsync(IDbConnection conn, LdapSettings s, DirUser u)
    {
        var v = s.MatchBy == "email" ? u.Email : u.Username;
        if (string.IsNullOrWhiteSpace(v)) return null;
        var col = s.MatchBy == "email" ? "email" : "username";
        var ids = (await conn.QueryAsync<int>($"select id from users where lower({col}) = lower(@v) limit 2", new { v = v.Trim() })).ToList();
        return ids.Count == 1 ? ids[0] : null;
    }

    /// <param name="beforeBind">Gọi với tài khoản ERP đã khớp trước khi gửi mật khẩu lên máy chủ LDAP — ném lỗi để dừng (vd tài khoản đang khoá).</param>
    public async Task<LdapLoginResult> TryLoginAsync(IDbConnection db, string username, string? password, Func<int, Task> beforeBind)
    {
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrEmpty(password)) return new(LdapOutcome.Fallback);
        var s = await SettingsAsync(db);
        if (!s.Ready) return new(LdapOutcome.Fallback);
        LdapConnection ld;
        DirUser u;
        int? local;
        try
        {
            ld = await ConnectAsync(s);
        }
        catch (Exception e) when (e is LdapException or System.Net.Sockets.SocketException or IOException or TimeoutException or OperationCanceledException)
        {
            log.LogWarning(e, "LDAP không kết nối được khi đăng nhập");
            return s.AllowLocalFallback ? new(LdapOutcome.Fallback) : Down();
        }
        using (ld)
        {
            try
            {
                var found = await SearchAsync(ld, s, LdapRules.UserFilter(s, username), 2);
                if (found.Count != 1) return new(LdapOutcome.Fallback);   // không có trên thư mục (hoặc trùng) → tài khoản cục bộ
                u = found[0];
            }
            catch (Exception e) when (e is LdapException or IOException or TimeoutException)
            {
                log.LogWarning(e, "LDAP không tìm được khi đăng nhập");
                return s.AllowLocalFallback ? new(LdapOutcome.Fallback) : Down();
            }
            local = await MatchAsync(db, s, u);
            if (local is int lid) await beforeBind(lid);
            try
            {
                await ld.BindAsync(u.Dn, password);
            }
            catch (LdapException e) when (e.ResultCode == LdapException.InvalidCredentials)
            {
                return new(LdapOutcome.InvalidPassword, local);
            }
            catch (Exception e) when (e is LdapException or IOException or TimeoutException)
            {
                log.LogWarning(e, "LDAP lỗi khi kiểm mật khẩu người dùng");
                return s.AllowLocalFallback ? new(LdapOutcome.Fallback) : Down();
            }
        }
        if (u.Disabled) return new(LdapOutcome.Disabled, local, "Tài khoản đã bị vô hiệu hoá trên thư mục công ty (Active Directory).");
        if (local is null)
            return new(LdapOutcome.NotLinked, null, "Tài khoản công ty đúng nhưng chưa có tài khoản ERP tương ứng — liên hệ quản trị để được cấp.");
        return new(LdapOutcome.Ok, local);
    }

    private static LdapLoginResult Down() => new(LdapOutcome.Unreachable, null, "Máy chủ đăng nhập công ty (LDAP) không phản hồi. Thử lại sau hoặc báo quản trị.");

    /// <summary>Kiểm tra: kết nối + bind dịch vụ; có tên → tìm và cho biết khớp tài khoản ERP nào.</summary>
    public async Task<object> TestAsync(IDbConnection db, LdapSettings s, string? username)
    {
        if (string.IsNullOrWhiteSpace(s.Host) || string.IsNullOrWhiteSpace(s.BaseDn)) throw new ErpException("Chưa lưu máy chủ và Base DN.");
        try
        {
            using var ld = await ConnectAsync(s);
            if (string.IsNullOrWhiteSpace(username))
                return new { ok = true, message = $"Kết nối và bind {(string.IsNullOrWhiteSpace(s.BindDn) ? "ẩn danh" : "tài khoản dịch vụ")} thành công ({s.Host}:{s.Port}{(s.UseSsl ? ", SSL" : "")})." };
            var found = await SearchAsync(ld, s, LdapRules.UserFilter(s, username), 2);
            if (found.Count == 0) return new { ok = true, message = $"Kết nối được nhưng không tìm thấy \"{username.Trim()}\" với bộ lọc hiện tại." };
            if (found.Count > 1) return new { ok = false, message = $"Bộ lọc trả về nhiều hơn một người cho \"{username.Trim()}\" — sửa bộ lọc cho chặt hơn." };
            var u = found[0];
            var local = await MatchAsync(db, s, u);
            var localName = local is int id ? await db.ExecuteScalarAsync<string>("select username from users where id = @id", new { id }) : null;
            return new
            {
                ok = true,
                message = (local is null ? $"Tìm thấy {u.Name ?? u.Dn} nhưng chưa khớp tài khoản ERP nào." : $"Tìm thấy {u.Name ?? u.Dn} → tài khoản ERP {localName}.")
                    + (u.Disabled ? " Tài khoản đang bị vô hiệu trên thư mục." : ""),
                user = new { dn = u.Dn, username = u.Username, email = u.Email, name = u.Name, disabled = u.Disabled, erp_user = localName },
            };
        }
        catch (Exception e) when (e is LdapException or System.Net.Sockets.SocketException or IOException or TimeoutException)
        {
            return new { ok = false, message = "Không kết nối / bind được máy chủ LDAP: " + (e is LdapException le ? $"{le.ResultCodeToString()} {le.LdapErrorMessage}".Trim() : e.Message) };
        }
    }

    public async Task<List<DirUser>> ListAsync(LdapSettings s, int max)
    {
        using var ld = await ConnectAsync(s);
        return await SearchAsync(ld, s, s.Filter.Replace("{0}", "*"), max);
    }
}

public static class LdapEndpoints
{
    private const int SyncMax = 5000;

    public static void Map(RouteGroupBuilder g)
    {
        // g: /admin/login-security (sys.admin)
        g.MapGet("/ldap", async (Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var s = await LdapService.SettingsAsync(conn);
            return Results.Ok(new
            {
                enabled = s.Enabled, host = s.Host, port = s.Port, use_ssl = s.UseSsl, bind_dn = s.BindDn, has_bind_password = !string.IsNullOrEmpty(s.BindPasswordEnc),
                base_dn = s.BaseDn, user_filter = s.UserFilter, username_attr = s.UsernameAttr, email_attr = s.EmailAttr, match_by = s.MatchBy,
                allow_local_fallback = s.AllowLocalFallback, updated_at = s.UpdatedAt, last_sync_at = s.LastSyncAt,
                defaults = new { user_filter = LdapRules.DefaultFilter, username_attr = "sAMAccountName", email_attr = "mail" },
                match_modes = LdapRules.MatchLabels.Select(kv => new { code = kv.Key, label = kv.Value }),
            });
        });

        g.MapPut("/ldap", async (HttpContext ctx, Db db, LdapService ldap, LdapSettingsInput i) =>
        {
            static string? T(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();
            var s = new LdapSettings
            {
                Enabled = i.Enabled, Host = T(i.Host), Port = i.Port ?? (i.UseSsl ? 636 : 389), UseSsl = i.UseSsl, BindDn = T(i.BindDn), BaseDn = T(i.BaseDn),
                UserFilter = T(i.UserFilter), UsernameAttr = T(i.UsernameAttr), EmailAttr = T(i.EmailAttr), MatchBy = T(i.MatchBy) ?? "username",
                AllowLocalFallback = i.AllowLocalFallback,
            };
            var errs = LdapRules.Validate(s);
            if (errs.Count > 0) throw new ErpException(string.Join(" ", errs));
            await using var conn = await db.OpenAsync();
            var cur = await LdapService.SettingsAsync(conn);
            // Để trống mật khẩu = giữ mật khẩu đã lưu; ClearBindPassword = xoá.
            var enc = i.ClearBindPassword ? null : string.IsNullOrEmpty(i.BindPassword) ? cur.BindPasswordEnc : ldap.Protect(i.BindPassword);
            await conn.ExecuteAsync("""
                update ldap_settings set enabled = @Enabled, host = @Host, port = @Port, use_ssl = @UseSsl, bind_dn = @BindDn, bind_password_enc = @enc,
                    base_dn = @BaseDn, user_filter = @UserFilter, username_attr = @UsernameAttr, email_attr = @EmailAttr, match_by = @MatchBy,
                    allow_local_fallback = @AllowLocalFallback, updated_at = now(), updated_by = @by
                where id = 1
                """, new { s.Enabled, s.Host, s.Port, s.UseSsl, s.BindDn, enc, s.BaseDn, s.UserFilter, s.UsernameAttr, s.EmailAttr, s.MatchBy, s.AllowLocalFallback, by = ctx.UserId() });
            await Audit.WriteAsync(conn, null, null, ctx.UserId(), "update", "ldap_settings", 1,
                $"{(s.Enabled ? "bật" : "tắt")}; {s.Host}:{s.Port}{(s.UseSsl ? " SSL" : "")}; base {s.BaseDn}; khớp {s.MatchBy}; dự phòng mật khẩu ERP {s.AllowLocalFallback}"
                + (i.ClearBindPassword ? "; xoá mật khẩu bind" : !string.IsNullOrEmpty(i.BindPassword) ? "; đổi mật khẩu bind" : ""));
            return Results.Ok();
        });

        g.MapPost("/ldap/test", async (Db db, LdapService ldap, LdapTestInput i) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await ldap.TestAsync(conn, await LdapService.SettingsAsync(conn), i.Username));
        });

        // Đồng bộ: liệt kê người trên thư mục + khớp tài khoản ERP; apply=true → khoá tài khoản ERP của người đã bị vô hiệu trên AD (kết thúc phiên).
        g.MapPost("/ldap/sync", async (HttpContext ctx, Db db, LdapService ldap, SessionGuard guard, bool? apply) =>
        {
            await using var conn = await db.OpenAsync();
            var s = await LdapService.SettingsAsync(conn);
            if (string.IsNullOrWhiteSpace(s.Host) || string.IsNullOrWhiteSpace(s.BaseDn)) throw new ErpException("Chưa lưu máy chủ và Base DN.");
            List<DirUser> all;
            try { all = await ldap.ListAsync(s, SyncMax); }
            catch (Exception e) when (e is LdapException or System.Net.Sockets.SocketException or IOException or TimeoutException)
            {
                throw new ErpException("Không đọc được thư mục: " + (e is LdapException le ? $"{le.ResultCodeToString()} {le.LdapErrorMessage}".Trim() : e.Message), 502);
            }
            var users = (await conn.QueryAsync<(int Id, string Username, bool IsActive, bool IsAdmin)>("select id, username, is_active, is_admin from users"))
                .ToDictionary(x => x.Id);
            var rows = new List<object>();
            int linked = 0, toLock = 0, locked = 0;
            foreach (var u in all)
            {
                var id = await LdapService.MatchAsync(conn, s, u);
                var erp = id is int k ? users[k] : default;
                if (id is not null) linked++;
                // Không tự khoá chính người đang đồng bộ.
                var need = u.Disabled && id is not null && erp.IsActive && id != ctx.UserId();
                if (need)
                {
                    toLock++;
                    if (apply == true)
                    {
                        await conn.ExecuteAsync("update users set is_active = false where id = @id", new { id });
                        await guard.RevokeUserAsync(conn, null, id!.Value, "disabled", ctx.UserId());
                        await Audit.WriteAsync(conn, null, null, ctx.UserId(), "deactivate", "user", id, $"vô hiệu trên thư mục LDAP ({u.Dn})");
                        locked++;
                    }
                }
                rows.Add(new
                {
                    dn = u.Dn, username = u.Username, email = u.Email, name = u.Name, disabled = u.Disabled,
                    erp_user = id is null ? null : erp.Username, erp_active = id is null ? (bool?)null : (need && apply == true ? false : erp.IsActive), to_lock = need,
                });
            }
            if (apply == true)
            {
                await conn.ExecuteAsync("update ldap_settings set last_sync_at = now() where id = 1");
                await Audit.WriteAsync(conn, null, null, ctx.UserId(), "sync", "ldap_settings", 1, $"{all.Count} người, khớp {linked}, khoá {locked}");
            }
            return Results.Ok(new { total = all.Count, linked, unlinked = all.Count - linked, to_lock = toLock, locked, truncated = all.Count >= SyncMax, rows });
        });
    }
}
