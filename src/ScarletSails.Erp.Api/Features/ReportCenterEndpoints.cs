using System.Data;
using System.Security.Claims;
using Dapper;
using Microsoft.AspNetCore.Routing.Patterns;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>Một endpoint thuộc báo cáo: đường dẫn khai trong danh mục, các báo cáo có nó, có phải xuất / in, hay là xuất chung (báo cáo lấy từ header X-Screen).</summary>
public sealed record ReportGateRoute(string Route, string[] Codes, bool Export, bool ByHeader);

/// <summary>
/// Chặn phía máy chủ theo cấu hình từng báo cáo (195). Lúc chạy dò endpoint của các đường dẫn khai trong danh mục (khớp mẫu route thật);
/// gọi trong CompanyScope sau khi đã biết đơn vị. Đường dẫn dùng chung: được dùng nếu xem được ít nhất một báo cáo có nó.
/// Xuất chung (/export/xlsx|pdf — lưới gửi dòng lên): báo cáo lấy từ header X-Screen màn đang mở; header do trình duyệt gửi nên chỉ là chặn
/// thao tác thông thường (dữ liệu đã hiện trên màn hình người đó được xem), không phải ranh giới bảo mật.
/// </summary>
public sealed class ReportGate
{
    public const string ScreenHeader = "X-Screen";
    public const string ReportPermPrefix = "report:";

    // Khoá = "PHƯƠNG THỨC mẫu-route": endpoint của nhóm route có thể được dựng lại thành đối tượng khác, so theo mẫu mới chắc.
    private readonly Lazy<(Dictionary<string, ReportGateRoute> Map, List<string> Unresolved)> _index;

    public ReportGate(EndpointDataSource eds, ILogger<ReportGate> log)
        => _index = new(() =>
        {
            var r = Build(eds.Endpoints.OfType<RouteEndpoint>().ToList());
            if (r.Unresolved.Count > 0) log.LogWarning("Danh mục báo cáo: không tìm thấy endpoint cho {Routes}", string.Join(", ", r.Unresolved));
            return r;
        });

    public IReadOnlyList<string> Unresolved => _index.Value.Unresolved;
    public int RouteCount => _index.Value.Map.Count;

    private static (Dictionary<string, ReportGateRoute> Map, List<string> Unresolved) Build(List<RouteEndpoint> endpoints)
    {
        var map = new Dictionary<string, ReportGateRoute>(StringComparer.OrdinalIgnoreCase);
        var unresolved = new List<string>();
        foreach (var (route, codes) in ReportCatalog.OwnersByRoute())
        {
            var export = ReportCatalog.IsExportPath(route);
            var sample = ("/api" + route).Trim('/').Split('/');
            // Khớp nhiều mẫu (vd /x/{id} và /x/summary): lấy mẫu nhiều đoạn chữ cố định nhất — như định tuyến thật.
            var hits = endpoints
                .Where(e => export || Methods(e).Contains("GET"))
                .Select(e => (e, lit: Match(e.RoutePattern, sample)))
                .Where(x => x.lit >= 0).ToList();
            if (hits.Count == 0) { unresolved.Add(route); continue; }
            var best = hits.Max(x => x.lit);
            foreach (var (e, _) in hits.Where(x => x.lit == best))
                foreach (var m in Methods(e).Where(m => export || m == "GET"))
                {
                    var key = Key(m, e.RoutePattern.RawText);
                    var all = map.TryGetValue(key, out var prev) ? prev.Codes.Union(codes).ToArray() : codes.ToArray();
                    map[key] = new(route, all, export, false);
                }
        }
        foreach (var e in endpoints.Where(e => e.RoutePattern.RawText?.StartsWith("/api/export/", StringComparison.OrdinalIgnoreCase) == true))
            foreach (var m in Methods(e))
                map[Key(m, e.RoutePattern.RawText)] = new(e.RoutePattern.RawText!, [], true, true);
        return (map, unresolved);
    }

    private static string Key(string method, string? pattern) => method + " " + pattern;

    private static IReadOnlyList<string> Methods(Endpoint e) => e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? [];

    /// <summary>-1 = không khớp; ngược lại = số đoạn chữ cố định. "{x}" ở đường dẫn mẫu chỉ khớp tham số.</summary>
    private static int Match(RoutePattern p, string[] sample)
    {
        if (p.PathSegments.Count != sample.Length) return -1;
        var literals = 0;
        for (var i = 0; i < sample.Length; i++)
        {
            var seg = p.PathSegments[i];
            if (seg.IsSimple && seg.Parts[0] is RoutePatternLiteralPart lit)
            {
                if (!string.Equals(lit.Content, sample[i], StringComparison.OrdinalIgnoreCase)) return -1;
                literals++;
            }
            else if (!seg.IsSimple || seg.Parts[0] is not RoutePatternParameterPart) return -1;
        }
        return literals;
    }

    /// <summary>null = cho qua; ngược lại = kết quả 403. Ghi nhật ký xuất khi qua được ở đường dẫn xuất.</summary>
    public async Task<IResult?> CheckAsync(HttpContext http, IDbConnection conn, int companyId)
    {
        if (http.GetEndpoint() is not RouteEndpoint ep || !_index.Value.Map.TryGetValue(Key(http.Request.Method, ep.RoutePattern.RawText), out var gr))
            return null;
        var codes = gr.Codes;
        string? screen = http.Request.Headers[ScreenHeader].FirstOrDefault();
        if (gr.ByHeader)
        {
            if (ReportCatalog.Find(screen) is null) return null;
            codes = [screen!];
        }
        else
            codes = ReportCatalog.EffectiveOwners(gr.Route, http.Request.Query["account"].FirstOrDefault(), codes);

        // Báo cáo của phân hệ đã tắt: chặn cả quản trị. Đường dẫn dùng chung nhiều báo cáo thì còn một báo cáo được dùng là qua.
        var off = codes.Select(c => AppModules.Hides(http.Modules(), c)).ToList();
        if (off.Count > 0 && off.All(m => m is not null)) return Results.Json(new { message = AppModules.OffMessage(off[0]!), code = "module_off" }, statusCode: 403);
        var userId = http.UserId();
        var acc = http.User.IsAdmin()
            ? ReportAccess.Full
            : ReportAccessRules.Combine((await AccessAsync(conn, companyId, userId, http.User, codes.Select(c => ReportCatalog.Find(c)!))).Values);
        if (!acc.CanView || (gr.Export && !acc.CanExport))
            return Results.Json(new { message = ReportAccessRules.DeniedMessage(acc, gr.Export), code = "report_denied" }, statusCode: 403);
        if (gr.Export)
        {
            var code = screen is not null && codes.Contains(screen) ? screen : codes[0];
            var detail = (http.Request.Path + http.Request.QueryString).ToString();
            await conn.ExecuteAsync("""
                insert into report_usage(company_id, user_id, report_code, action, detail) values (@companyId, @userId, @code, 'export', @detail)
                """, new { companyId, userId, code, detail = detail.Length > 300 ? detail[..300] : detail });
        }
        return null;
    }

    // Dapper không dựng record có tham số mảng (cột int[] trả về System.Array) — đọc qua lớp có thuộc tính.
    private sealed class SettingRow
    {
        public string ReportCode { get; set; } = "";
        public bool Enabled { get; set; }
        public bool CanExport { get; set; }
        public string? DisplayName { get; set; }
        public int[]? RoleIds { get; set; }
        public int[]? UserIds { get; set; }
    }

    public static async Task<List<ReportSetting>> SettingsAsync(IDbConnection conn, int companyId, IEnumerable<string>? codes = null)
        => (await conn.QueryAsync<SettingRow>("""
            select report_code as ReportCode, enabled as Enabled, can_export as CanExport, display_name as DisplayName, role_ids as RoleIds, user_ids as UserIds
            from report_settings where company_id = @companyId and (@codes::text[] is null or report_code = any(@codes))
            """, new { companyId, codes = codes?.ToArray() })).Select(r => new ReportSetting(r.ReportCode, r.Enabled, r.CanExport, r.DisplayName, r.RoleIds, r.UserIds)).ToList();

    /// <summary>Quyền từng báo cáo của một người trong đơn vị.</summary>
    public static async Task<Dictionary<string, ReportAccess>> AccessAsync(IDbConnection conn, int companyId, int userId, ClaimsPrincipal user, IEnumerable<ReportDef> defs)
    {
        var list = defs.ToList();
        var admin = user.IsAdmin();
        var modules = await ModuleEndpoints.OfAsync(conn, companyId);
        ReportAccess? Off(ReportDef d) => AppModules.Hides(modules, d.Code) is { } m ? new(false, false, $"phân hệ {m.Name} đang tắt.") : null;
        if (admin) return list.ToDictionary(d => d.Code, d => Off(d) ?? ReportAccess.Full);
        var settings = (await SettingsAsync(conn, companyId, list.Select(d => d.Code))).ToDictionary(s => s.ReportCode);
        var roleId = await conn.ExecuteScalarAsync<int?>("select role_id from users where id = @userId", new { userId });
        return list.ToDictionary(d => d.Code, d => Off(d) ?? ReportAccessRules.Evaluate(d, settings.GetValueOrDefault(d.Code), false, user.HasPerm, roleId, userId));
    }

    /// <summary>
    /// Hàm xét quyền cho trợ lý AI: quyền dạng "report:&lt;mã báo cáo&gt;" (công cụ cùng số liệu với báo cáo bảo mật) xét theo cấu hình báo cáo;
    /// quyền thường như cũ.
    /// </summary>
    public static async Task<Func<string, bool>> CanAsync(HttpContext ctx, Db db, IEnumerable<string> perms)
    {
        var user = ctx.User;
        var defs = perms.Where(p => p.StartsWith(ReportPermPrefix, StringComparison.Ordinal))
            .Select(p => ReportCatalog.Find(p[ReportPermPrefix.Length..])).OfType<ReportDef>().DistinctBy(d => d.Code).ToList();
        if (defs.Count == 0 || user.IsAdmin()) return user.HasPerm;
        await using var conn = await db.OpenAsync();
        var acc = await AccessAsync(conn, ctx.CompanyId(), ctx.UserId(), user, defs);
        return p => p.StartsWith(ReportPermPrefix, StringComparison.Ordinal)
            ? acc.TryGetValue(p[ReportPermPrefix.Length..], out var a) && a.CanView
            : user.HasPerm(p);
    }
}

public sealed record ReportFavoriteInput(string Code, bool On);
public sealed record ReportUseInput(string Code);
public sealed record ReportCenterOptionsInput(int UsageKeepMonths);
public sealed record ReportSettingPut(string Code, bool Enabled, bool CanExport, string? DisplayName, int[]? RoleIds, int[]? UserIds = null);

public static class ReportCenterEndpoints
{
    private sealed record UsageStat(string ReportCode, int Uses, DateTime LastUsed);
    private sealed record PresetRow(int Id, string ScreenKey, string Name, string Payload, DateTime CreatedAt);
    private sealed record RoleRow(int Id, string Code, string Name);
    private sealed record UserRow(int Id, string Username, string? FullName, bool IsActive);
    private sealed record UsageRow(long Id, string ReportCode, string Action, string? Detail, DateTime At, int? UserId, string? Username, string? FullName);

    /// <summary>Xoá nhật ký xem / xuất quá số tháng giữ (theo lô 10.000). 0 tháng = giữ mãi.</summary>
    public static async Task<long> PurgeUsageAsync(IDbConnection conn, CancellationToken ct = default)
    {
        var months = await conn.ExecuteScalarAsync<int>("select usage_keep_months from report_center_options where id = 1");
        if (months <= 0) return 0;
        long total = 0;
        while (!ct.IsCancellationRequested)
        {
            var n = await conn.ExecuteAsync("""
                delete from report_usage where id in (select id from report_usage where at < now() - make_interval(months => @months) order by id limit 10000)
                """, new { months });
            total += n;
            if (n < 10000) break;
        }
        return total;
    }

    /// <summary>Người dùng (không phải quản trị) được vào đơn vị — chọn cấp báo cáo riêng.</summary>
    private static async Task<List<UserRow>> CompanyUsersAsync(IDbConnection conn, int companyId)
        => (await conn.QueryAsync<UserRow>("""
            select u.id as Id, u.username as Username, u.full_name as FullName, u.is_active as IsActive from users u
            where not u.is_admin and exists (select 1 from user_companies uc where uc.user_id = u.id and uc.company_id = @companyId)
            order by u.is_active desc, coalesce(nullif(u.full_name, ''), u.username)
            """, new { companyId })).ToList();

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/report-center").RequireAuthorization().CompanyScope().ScopeAware();

        // Báo cáo của tôi: quyền từng báo cáo, tên hiển thị, yêu thích, dùng gần đây (180 ngày), bộ lọc đã lưu.
        g.MapGet("/my", async (HttpContext ctx, Db db) =>
        {
            var companyId = ctx.CompanyId();
            var userId = ctx.UserId();
            var defs = ReportCatalog.All.Where(d => ctx.User.HasPerm(d.Perm)).ToList();
            await using var conn = await db.OpenAsync();
            var settings = (await ReportGate.SettingsAsync(conn, companyId)).ToDictionary(s => s.ReportCode);
            var access = await ReportGate.AccessAsync(conn, companyId, userId, ctx.User, defs);
            var favs = (await conn.QueryAsync<string>("select report_code from report_favorites where user_id = @userId and company_id = @companyId",
                new { userId, companyId })).ToHashSet();
            var usage = (await conn.QueryAsync<UsageStat>("""
                select report_code as ReportCode, count(*)::int as Uses, max(at) as LastUsed from report_usage
                where user_id = @userId and company_id = @companyId and action = 'view' and at > now() - interval '180 days'
                group by report_code
                """, new { userId, companyId })).ToDictionary(u => u.ReportCode);
            var presets = (await conn.QueryAsync<PresetRow>("""
                select id as Id, screen_key as ScreenKey, name as Name, payload as Payload, created_at as CreatedAt from saved_filters
                where user_id = @userId and company_id = @companyId order by screen_key, name
                """, new { userId, companyId })).Where(p => ReportCatalog.Find(p.ScreenKey) is not null).ToList();
            return Results.Ok(new
            {
                reports = defs.Select(d =>
                {
                    var s = settings.GetValueOrDefault(d.Code);
                    var a = access[d.Code];
                    var u = usage.GetValueOrDefault(d.Code);
                    return new
                    {
                        code = d.Code, display_name = s?.DisplayName, can_view = a.CanView, can_export = a.CanExport, reason = a.Reason,
                        enabled = s?.Enabled ?? true, confidential = d.Confidential, favorite = favs.Contains(d.Code),
                        uses = u?.Uses ?? 0, last_used = u?.LastUsed,
                    };
                }),
                presets = presets.Select(p => new { id = p.Id, screen_key = p.ScreenKey, name = p.Name, payload = p.Payload, created_at = p.CreatedAt }),
            });
        });

        g.MapPost("/favorites", async (HttpContext ctx, Db db, ReportFavoriteInput input) =>
        {
            if (ReportCatalog.Find(input.Code) is null) throw new ErpException("Báo cáo không có trong danh mục.");
            await using var conn = await db.OpenAsync();
            await conn.ExecuteAsync(input.On
                ? "insert into report_favorites(user_id, company_id, report_code) values (@userId, @companyId, @code) on conflict do nothing"
                : "delete from report_favorites where user_id = @userId and company_id = @companyId and report_code = @code",
                new { userId = ctx.UserId(), companyId = ctx.CompanyId(), code = input.Code });
            return Results.Ok(new { ok = true });
        });

        // Ghi lần mở báo cáo (web gọi khi mở màn báo cáo). Không ghi lặp trong 1 phút (mở lại / hiển thị lại cùng màn).
        g.MapPost("/use", async (HttpContext ctx, Db db, ReportUseInput input) =>
        {
            var def = ReportCatalog.Find(input.Code) ?? throw new ErpException("Báo cáo không có trong danh mục.");
            var companyId = ctx.CompanyId();
            var userId = ctx.UserId();
            await using var conn = await db.OpenAsync();
            var acc = (await ReportGate.AccessAsync(conn, companyId, userId, ctx.User, [def]))[def.Code];
            if (!acc.CanView) return Results.Json(new { message = ReportAccessRules.DeniedMessage(acc, false), code = "report_denied" }, statusCode: 403);
            var n = await conn.ExecuteAsync("""
                insert into report_usage(company_id, user_id, report_code, action)
                select @companyId, @userId, @code, 'view'
                where not exists(select 1 from report_usage where user_id = @userId and company_id = @companyId and report_code = @code
                                 and action = 'view' and at > now() - interval '1 minute')
                """, new { companyId, userId, code = def.Code });
            return Results.Ok(new { logged = n > 0 });
        });

        var a = api.MapGroup("/admin/report-center").RequireAuthorization().CompanyScope().RequirePerm(Perm.SysAdmin);

        a.MapGet("", async (HttpContext ctx, Db db, ReportGate gate) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var settings = (await ReportGate.SettingsAsync(conn, companyId)).ToDictionary(s => s.ReportCode);
            var roles = (await conn.QueryAsync<RoleRow>("select id as Id, code as Code, name as Name from roles order by name")).ToList();
            var users = await CompanyUsersAsync(conn, companyId);
            return Results.Ok(new
            {
                reports = ReportCatalog.All.Select(d =>
                {
                    var s = settings.GetValueOrDefault(d.Code);
                    return new
                    {
                        code = d.Code, name = d.Name, module = d.Module, group = d.Group, perm = d.Perm, confidential = d.Confidential,
                        routes = d.Routes, enabled = s?.Enabled ?? true, can_export = s?.CanExport ?? true, display_name = s?.DisplayName,
                        role_ids = s?.RoleIds, user_ids = s?.UserIds, customized = s is not null,
                    };
                }),
                roles = roles.Select(r => new { id = r.Id, code = r.Code, name = r.Name }),
                users = users.Select(u => new { id = u.Id, username = u.Username, full_name = u.FullName, is_active = u.IsActive }),
                unresolved = gate.Unresolved,
                gated_endpoints = gate.RouteCount,
            });
        });

        a.MapPut("/settings", async (HttpContext ctx, Db db, ReportSettingPut input) =>
        {
            var def = ReportCatalog.Find(input.Code) ?? throw new ErpException("Báo cáo không có trong danh mục.");
            var companyId = ctx.CompanyId();
            var userId = ctx.UserId();
            await using var conn = await db.OpenAsync();
            var known = (await conn.QueryAsync<int>("select id from roles")).ToHashSet();
            var knownUsers = (await CompanyUsersAsync(conn, companyId)).Select(u => u.Id).ToHashSet();
            var s = ReportAccessRules.Validate(new(input.Enabled, input.CanExport, input.DisplayName, input.RoleIds, input.UserIds), known, knownUsers);
            await using var tx = await conn.BeginTransactionAsync();
            if (ReportAccessRules.IsDefault(s))
                await conn.ExecuteAsync("delete from report_settings where company_id = @companyId and report_code = @code", new { companyId, code = def.Code }, tx);
            else
                await conn.ExecuteAsync("""
                    insert into report_settings(company_id, report_code, enabled, can_export, display_name, role_ids, user_ids, updated_at, updated_by)
                    values (@companyId, @code, @Enabled, @CanExport, @DisplayName, @RoleIds, @UserIds, now(), @userId)
                    on conflict (company_id, report_code) do update set enabled = excluded.enabled, can_export = excluded.can_export,
                        display_name = excluded.display_name, role_ids = excluded.role_ids, user_ids = excluded.user_ids, updated_at = now(), updated_by = excluded.updated_by
                    """, new { companyId, code = def.Code, s.Enabled, s.CanExport, s.DisplayName, s.RoleIds, s.UserIds, userId }, tx);
            await Audit.WriteAsync(conn, tx, companyId, userId, "update", "report_settings", def.Code,
                $"bật={s.Enabled}, được xuất={s.CanExport}, tên={s.DisplayName ?? "(mặc định)"}, vai trò={(s.RoleIds is null ? (s.UserIds is null ? "(mọi vai trò)" : "(không)") : string.Join(",", s.RoleIds))}"
                + (s.UserIds is null ? "" : $", người dùng={string.Join(",", s.UserIds)}"));
            await tx.CommitAsync();
            return Results.Ok(new { ok = true, customized = !ReportAccessRules.IsDefault(s) });
        });

        // Thời hạn giữ nhật ký xem / xuất (201) — dùng chung mọi đơn vị; tác vụ nền report-usage-purge xoá dòng quá hạn.
        a.MapGet("/options", async (Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var o = await conn.QuerySingleAsync<(int Months, DateTime? UpdatedAt)>("select usage_keep_months, updated_at from report_center_options where id = 1");
            var stats = await conn.QuerySingleAsync<(long Count, DateTime? Oldest)>("select count(*), min(at) from report_usage");
            return Results.Ok(new { usage_keep_months = o.Months, updated_at = o.UpdatedAt, usage_total = stats.Count, usage_oldest = stats.Oldest });
        });
        a.MapPut("/options", async (HttpContext ctx, Db db, ReportCenterOptionsInput input) =>
        {
            var months = ReportAccessRules.ValidateUsageKeepMonths(input.UsageKeepMonths);
            await using var conn = await db.OpenAsync();
            await conn.ExecuteAsync("update report_center_options set usage_keep_months = @months, updated_at = now(), updated_by = @by where id = 1",
                new { months, by = ctx.UserId() });
            await Audit.WriteAsync(conn, null, null, ctx.UserId(), "update", "report_center_options", 1,
                months == 0 ? "giữ nhật ký xem / xuất báo cáo mãi" : $"giữ nhật ký xem / xuất báo cáo {months} tháng");
            return Results.Ok(new { ok = true });
        });
        a.MapPost("/options/purge", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var n = await PurgeUsageAsync(conn);
            await Audit.WriteAsync(conn, null, null, ctx.UserId(), "purge", "report_center_options", 1, $"xoá {n} dòng nhật ký xem / xuất báo cáo quá hạn");
            return Results.Ok(new { deleted = n });
        });

        // Nhật ký xem / xuất báo cáo.
        a.MapGet("/usage", async (HttpContext ctx, Db db, string? code, int? userId, string? action, DateTime? from, DateTime? to, int? limit) =>
        {
            if (action is not (null or "" or "view" or "export")) throw new ErpException("Thao tác không hợp lệ.");
            var take = Math.Clamp(limit ?? 500, 1, 5000);
            await using var conn = await db.OpenAsync();
            var rows = await conn.QueryAsync<UsageRow>("""
                select r.id as Id, r.report_code as ReportCode, r.action as Action, r.detail as Detail, r.at as At,
                       r.user_id as UserId, u.username as Username, u.full_name as FullName
                from report_usage r left join users u on u.id = r.user_id
                where r.company_id = @companyId and (@code::text is null or r.report_code = @code) and (@userId::int is null or r.user_id = @userId)
                  and (@action::text is null or r.action = @action) and (@from::timestamptz is null or r.at >= @from)
                  and (@to::timestamptz is null or r.at < @to + interval '1 day')
                order by r.at desc limit @take
                """, new { companyId = ctx.CompanyId(), code = string.IsNullOrEmpty(code) ? null : code, userId,
                    action = string.IsNullOrEmpty(action) ? null : action, from, to, take });
            return Results.Ok(rows.Select(r => new
            {
                id = r.Id, report_code = r.ReportCode, name = ReportCatalog.Find(r.ReportCode)?.Name ?? r.ReportCode, action = r.Action,
                detail = r.Detail, at = r.At, user_id = r.UserId, username = r.Username, full_name = r.FullName,
            }));
        });
    }
}
