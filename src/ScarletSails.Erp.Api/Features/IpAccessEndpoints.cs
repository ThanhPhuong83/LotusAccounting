using System.Data;
using System.Net;
using System.Text.Json;
using System.Collections.Concurrent;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record IpRoleInput(int RoleId, bool Exempt, List<IpRangeEntry>? Ranges);
public sealed record IpPolicyInput(bool Enabled, bool AdminsExempt, List<IpRangeEntry>? Ranges, List<IpRoleInput>? Roles);
public sealed record IpTestInput(string? Ip, IpPolicyInput Policy);

/// <summary>
/// Giới hạn IP (188): chính sách chung + theo vai trò, giữ 15 giây; thông tin quản trị / vai trò của người dùng giữ 15 giây.
/// Biến môi trường <c>IpAccess__Disabled=true</c> tắt hẳn (khẩn cấp, khi quản trị tự khoá mình).
/// </summary>
public sealed class IpAccessGuard(Db db, IConfiguration cfg)
{
    private static readonly TimeSpan CacheFor = TimeSpan.FromSeconds(15);
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private (IpAccessPolicy Policy, Dictionary<int, IpRoleRule> Roles, DateTime At)? _rules;
    private readonly ConcurrentDictionary<int, (bool IsAdmin, int? RoleId, DateTime At)> _users = new();

    public bool EmergencyDisabled => cfg.GetValue<bool>("IpAccess:Disabled");

    public void Invalidate() { _rules = null; _users.Clear(); }

    internal static List<IpRangeEntry> Ranges(string? json)
        => string.IsNullOrWhiteSpace(json) ? [] : JsonSerializer.Deserialize<List<IpRangeEntry>>(json, Json) ?? [];

    public async Task<(IpAccessPolicy Policy, Dictionary<int, IpRoleRule> Roles)> RulesAsync(IDbConnection? conn = null)
    {
        if (_rules is { } r && DateTime.UtcNow - r.At < CacheFor) return (r.Policy, r.Roles);
        var own = conn is null;
        var c = conn ?? await db.OpenAsync();
        try
        {
            var p = await c.QuerySingleOrDefaultAsync("select ip_enabled, ip_ranges::text as ip_ranges, ip_admins_exempt from login_policy where id = 1");
            var policy = p is null ? IpAccessPolicy.Default : new IpAccessPolicy((bool)p.ip_enabled, Ranges((string)p.ip_ranges), (bool)p.ip_admins_exempt);
            var roles = (await c.QueryAsync("select id, ip_exempt, ip_ranges::text as ip_ranges from roles"))
                .ToDictionary(x => (int)x.id, x => new IpRoleRule((int)x.id, (bool)x.ip_exempt, Ranges((string)x.ip_ranges)));
            _rules = (policy, roles, DateTime.UtcNow);
            return (policy, roles);
        }
        finally
        {
            if (own) c.Dispose();
        }
    }

    public async Task<bool> AllowedAsync(IDbConnection? conn, bool isAdmin, int? roleId, IPAddress? ip)
    {
        if (EmergencyDisabled) return true;
        var (p, roles) = await RulesAsync(conn);
        if (!p.Enabled) return true;
        return IpAccessRules.Allowed(p, roleId is int r ? roles.GetValueOrDefault(r) : null, isAdmin, ip);
    }

    /// <summary>Kiểm ở mỗi yêu cầu (đã có phiên): tra quản trị / vai trò của người dùng (giữ 15 giây).</summary>
    public async Task<bool> AllowedForUserAsync(int userId, IPAddress? ip)
    {
        if (EmergencyDisabled) return true;
        var (p, _) = await RulesAsync();
        if (!p.Enabled) return true;
        if (!_users.TryGetValue(userId, out var u) || DateTime.UtcNow - u.At >= CacheFor)
        {
            await using var conn = await db.OpenAsync();
            var row = await conn.QuerySingleOrDefaultAsync("select is_admin, role_id from users where id = @userId", new { userId });
            u = row is null ? (false, null, DateTime.UtcNow) : ((bool)row.is_admin, (int?)row.role_id, DateTime.UtcNow);
            _users[userId] = u;
        }
        return await AllowedAsync(null, u.IsAdmin, u.RoleId, ip);
    }
}

public static class IpAccessEndpoints
{
    /// <summary>Dựng chính sách từ dữ liệu nhập (chưa lưu), kiểm lỗi. Bật thì phải có ít nhất một dải chung.</summary>
    internal static (IpAccessPolicy Policy, List<IpRoleRule> Roles, List<string> Errors) Build(IpPolicyInput i, IReadOnlyDictionary<int, string> roleNames)
    {
        var (ranges, errs) = IpAccessRules.Clean(i.Ranges, "Dải chung");
        var roles = new List<IpRoleRule>();
        foreach (var r in i.Roles ?? [])
        {
            if (!roleNames.TryGetValue(r.RoleId, out var name)) { errs.Add($"Không có vai trò {r.RoleId}."); continue; }
            var (rr, re) = IpAccessRules.Clean(r.Ranges, $"Vai trò {name}");
            errs.AddRange(re);
            if (roles.All(x => x.RoleId != r.RoleId)) roles.Add(new IpRoleRule(r.RoleId, r.Exempt, rr));
        }
        if (i.Enabled && ranges.Count == 0) errs.Add("Bật giới hạn IP thì phải có ít nhất một dải IP chung (văn phòng / VPN).");
        return (new IpAccessPolicy(i.Enabled, ranges, i.AdminsExempt), roles, errs);
    }

    public static void Map(RouteGroupBuilder g)
    {
        // g: /admin/login-security (sys.admin)
        g.MapGet("/ip-policy", async (HttpContext ctx, Db db, IpAccessGuard guard) =>
        {
            await using var conn = await db.OpenAsync();
            var (p, rules) = await guard.RulesAsync(conn);
            var roles = (await conn.QueryAsync("""
                select r.id, r.code, r.name, (select count(*) from users u where u.role_id = r.id and u.is_active)::int as users
                from roles r order by r.code
                """)).Select(r =>
            {
                var rule = rules.GetValueOrDefault((int)r.id);
                return new { id = (int)r.id, code = (string)r.code, name = (string)r.name, users = (int)r.users, exempt = rule?.Exempt ?? false, ranges = rule?.Ranges ?? [] };
            }).ToList();
            var admins = await conn.ExecuteScalarAsync<int>("select count(*)::int from users where is_admin and is_active");
            return Results.Ok(new
            {
                enabled = p.Enabled, admins_exempt = p.AdminsExempt, ranges = p.Ranges, roles, admins,
                current_ip = ctx.Connection.RemoteIpAddress is { } ip ? IpRule.Normalize(ip).ToString() : null,
                emergency_disabled = guard.EmergencyDisabled, limits = new { ranges = IpAccessRules.MaxRanges, note = IpAccessRules.MaxNote },
            });
        });

        g.MapPut("/ip-policy", async (HttpContext ctx, Db db, IpAccessGuard guard, SessionGuard sessions, IpPolicyInput i) =>
        {
            await using var conn = await db.OpenAsync();
            var names = (await conn.QueryAsync<(int Id, string Name)>("select id, name from roles")).ToDictionary(x => x.Id, x => x.Name);
            var (p, roles, errs) = Build(i, names);
            if (errs.Count > 0) throw new ErpException(string.Join(" ", errs));
            // Không cho quản trị tự khoá mình: theo chính sách mới, chính người lưu (từ địa chỉ hiện tại) phải còn dùng được.
            var me = await conn.QuerySingleAsync("select is_admin, role_id from users where id = @id", new { id = ctx.UserId() });
            var ip = ctx.Connection.RemoteIpAddress;
            if (!IpAccessRules.Allowed(p, (int?)me.role_id is int rid ? roles.FirstOrDefault(r => r.RoleId == rid) : null, (bool)me.is_admin, ip))
                throw new ErpException($"Bạn đang truy cập từ địa chỉ IP {(ip is null ? "?" : IpRule.Normalize(ip))} — chính sách này sẽ chặn chính bạn. Thêm dải chứa địa chỉ này (hoặc miễn quản trị) rồi lưu lại.");
            await using var tx = await conn.BeginTransactionAsync();
            await conn.ExecuteAsync("""
                update login_policy set ip_enabled = @Enabled, ip_ranges = @ranges::jsonb, ip_admins_exempt = @AdminsExempt, updated_at = now(), updated_by = @by where id = 1
                """, new { p.Enabled, ranges = JsonSerializer.Serialize(p.Ranges, IpAccessGuard.Json), p.AdminsExempt, by = ctx.UserId() }, tx);
            await conn.ExecuteAsync("update roles set ip_exempt = false, ip_ranges = '[]'::jsonb where ip_exempt or ip_ranges <> '[]'::jsonb", transaction: tx);
            foreach (var r in roles)
                await conn.ExecuteAsync("update roles set ip_exempt = @Exempt, ip_ranges = @ranges::jsonb where id = @RoleId",
                    new { r.Exempt, ranges = JsonSerializer.Serialize(r.Ranges, IpAccessGuard.Json), r.RoleId }, tx);
            var roleText = string.Join("; ", roles.Where(r => r.Exempt || r.Ranges.Count > 0)
                .Select(r => $"{names[r.RoleId]}: {(r.Exempt ? "miễn" : string.Join(", ", r.Ranges.Select(x => x.Range)))}"));
            await Audit.WriteAsync(conn, tx, null, ctx.UserId(), "update", "ip_policy", 1,
                $"{(p.Enabled ? "bật" : "tắt")}; chung: {string.Join(", ", p.Ranges.Select(x => x.Range))}; miễn quản trị {p.AdminsExempt}" + (roleText.Length > 0 ? "; " + roleText : ""));
            await tx.CommitAsync();
            guard.Invalidate();
            sessions.InvalidateAll();
            return Results.Ok();
        });

        // Thử một địa chỉ với chính sách đang sửa (chưa lưu): dải chung, quản trị, từng vai trò.
        g.MapPost("/ip-policy/test", async (Db db, IpTestInput t) =>
        {
            if (string.IsNullOrWhiteSpace(t.Ip) || !IPAddress.TryParse(t.Ip.Trim(), out var ip)) throw new ErpException("Nhập một địa chỉ IP để thử.");
            await using var conn = await db.OpenAsync();
            var names = (await conn.QueryAsync<(int Id, string Name)>("select id, name from roles order by code")).ToList();
            var (draft, roles, errs) = Build(t.Policy with { Enabled = false }, names.ToDictionary(x => x.Id, x => x.Name));
            if (errs.Count > 0) throw new ErpException(string.Join(" ", errs));
            var p = draft with { Enabled = true };
            return Results.Ok(new
            {
                ip = IpRule.Normalize(ip).ToString(),
                common = IpAccessRules.Matches(p.Ranges, ip),
                admins = IpAccessRules.Allowed(p, null, true, ip),
                no_role = IpAccessRules.Allowed(p, null, false, ip),
                roles = names.Select(n => new { id = n.Id, name = n.Name, allowed = IpAccessRules.Allowed(p, roles.FirstOrDefault(r => r.RoleId == n.Id), false, ip) }),
            });
        });
    }
}
