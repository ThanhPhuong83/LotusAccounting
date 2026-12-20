using System.Data;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record DataScopeInput(int[]? WarehouseIds, int[]? StatCodeIds, int[]? JobIds, int[]? PlantIds = null);
public sealed record SodRuleInput(string Code, string Name, string PermA, string PermB, string? Risk, bool IsActive = true);
public sealed record SodAcceptInput(int RuleId, int UserId, string Reason, string Mitigation, DateTime? ExpiresOn);
public sealed record SodRevokeInput(string? Note);
public sealed record SodPreviewInput(int? UserId, int? RoleId, bool IsAdmin, string[]? Permissions, int[]? CompanyIds);

/// <summary>
/// Phạm vi dữ liệu theo người dùng (kho / mã thống kê / vụ việc trong từng đơn vị) và quy tắc xung đột quyền (phân tách nhiệm vụ):
/// bộ quy tắc mặc định sửa được theo đơn vị, báo cáo người dùng vi phạm, chấp nhận rủi ro có lý do + biện pháp bù đắp + hạn (ghi người chấp nhận).
/// </summary>
public static class AccessControlEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("").RequireAuthorization().CompanyScope();

        // Phạm vi của chính mình (web ẩn chức năng không dùng được).
        g.MapGet("/data-scope/me", async (HttpContext ctx, Db db) =>
        {
            var s = ctx.DataScope();
            await using var conn = await db.OpenAsync();
            return Results.Ok(new
            {
                restricted = s.Restricted,
                // Phân hệ đã tắt (262): web ẩn màn, ô nhập theo hai danh sách này.
                modules_off = AppModules.All.Where(m => !AppModules.IsOn(ctx.Modules(), m.Code)).Select(m => m.Code).Concat(await PlantStore.OnAsync(conn, null, ctx.CompanyId()) ? [] : ["multi-plant"]).Concat(await TollStore.OnAsync(conn, null, ctx.CompanyId()) ? [] : ["toll"]).Concat(await ShopfloorStore.OnAsync(conn, null, ctx.CompanyId()) ? [] : ["shopfloor"]),
                hidden_screens = (string[])[.. AppModules.ScreenLists(ctx.Modules()).Hidden, .. await PlantStore.OnAsync(conn, null, ctx.CompanyId()) ? Array.Empty<string>() : ["costing/plants", "inventory/plant-transfers"],
                    .. await TollStore.OnAsync(conn, null, ctx.CompanyId()) ? Array.Empty<string>() : ["costing/toll-orders"],
                    .. await ShopfloorStore.OnAsync(conn, null, ctx.CompanyId()) ? Array.Empty<string>() : ["costing/shopfloor", "costing/oee", "costing/worker-output"]],
                shown_screens = AppModules.ScreenLists(ctx.Modules()).Shown,
                // Chức năng thuộc phân hệ lớn nào (319): phần đơn vị sửa khác mặc định.
                screen_suites = await ModuleEndpoints.SuitesAsync(conn, ctx.CompanyId()),
                warehouses = s.Warehouses is null ? null : await conn.QueryAsync("select id, code, name from warehouses where id = any(@ids) order by code", new { ids = s.Warehouses }),
                stat_codes = s.StatCodes is null ? null : await conn.QueryAsync("select id, code, name from stat_codes where id = any(@ids) order by code", new { ids = s.StatCodes }),
                jobs = s.Jobs is null ? null : await conn.QueryAsync("select id, code, name from jobs where id = any(@ids) order by code", new { ids = s.Jobs }),
            });
        }).ScopeAware();

        // ---------------- Phạm vi dữ liệu người dùng (quản trị) ----------------
        g.MapGet("/data-scope/users", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var companyId = ctx.CompanyId();
            var users = (await conn.QueryAsync("""
                select u.id, u.username, u.full_name, u.is_admin, u.is_active, r.name as role_name
                from users u left join roles r on r.id = u.role_id
                where u.is_admin or exists(select 1 from user_companies uc where uc.user_id = u.id and uc.company_id = @companyId)
                order by u.username
                """, new { companyId })).Cast<IDictionary<string, object?>>().ToList();
            var items = (await conn.QueryAsync<(int UserId, string Dim, int RefId, string Code, string Name)>("""
                select s.user_id, 'warehouse', w.id, w.code, w.name from user_data_scopes s join warehouses w on w.id = s.warehouse_id where s.company_id = @companyId
                union all
                select s.user_id, 'stat_code', c.id, c.code, c.name from user_data_scopes s join stat_codes c on c.id = s.stat_code_id where s.company_id = @companyId
                union all
                select s.user_id, 'job', j.id, j.code, j.name from user_data_scopes s join jobs j on j.id = s.job_id where s.company_id = @companyId
                union all
                select s.user_id, 'plant', p.id, p.code, p.name from user_data_scopes s join plants p on p.id = s.plant_id where s.company_id = @companyId
                order by 1, 2, 4
                """, new { companyId })).ToList();
            foreach (var u in users)
            {
                var uid = (int)u["id"]!;
                object Dim(string d) => items.Where(i => i.UserId == uid && i.Dim == d).Select(i => new { id = i.RefId, code = i.Code, name = i.Name }).ToList();
                u["warehouses"] = Dim("warehouse");
                u["stat_codes"] = Dim("stat_code");
                u["jobs"] = Dim("job");
                u["plants"] = Dim("plant");
                u["restricted"] = items.Any(i => i.UserId == uid);
            }
            return Results.Ok(users);
        }).RequirePerm(Perm.SysAdmin);

        g.MapPut("/data-scope/users/{userId:int}", async (HttpContext ctx, Db db, int userId, DataScopeInput input) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var u = await conn.QuerySingleOrDefaultAsync<(string Username, bool IsAdmin, bool Member)?>("""
                select username, is_admin, exists(select 1 from user_companies uc where uc.user_id = u.id and uc.company_id = @companyId)
                from users u where u.id = @userId
                """, new { userId, companyId }, tx) ?? throw new ErpException("Không tìm thấy người dùng.", 404);
            var w = (input.WarehouseIds ?? []).Distinct().ToArray();
            var sc = (input.StatCodeIds ?? []).Distinct().ToArray();
            var j = (input.JobIds ?? []).Distinct().ToArray();
            var pl = (input.PlantIds ?? []).Distinct().ToArray();
            var any = w.Length + sc.Length + j.Length + pl.Length > 0;
            if (any && u.IsAdmin) throw new ErpException("Quản trị hệ thống có toàn quyền — không giới hạn phạm vi dữ liệu được. Bỏ quyền quản trị trước.");
            if (any && !u.Member) throw new ErpException("Người dùng chưa được phép làm việc với đơn vị này.");
            if (w.Length > 0 && await conn.ExecuteScalarAsync<int>("select count(*)::int from warehouses where company_id = @companyId and id = any(@w)", new { companyId, w }, tx) != w.Length)
                throw new ErpException("Có kho không thuộc đơn vị đang làm việc.");
            if (sc.Length > 0 && await conn.ExecuteScalarAsync<int>("select count(*)::int from stat_codes where company_id = @companyId and id = any(@sc)", new { companyId, sc }, tx) != sc.Length)
                throw new ErpException("Có mã thống kê không thuộc đơn vị đang làm việc.");
            if (j.Length > 0 && await conn.ExecuteScalarAsync<int>("select count(*)::int from jobs where company_id = @companyId and id = any(@j)", new { companyId, j }, tx) != j.Length)
                throw new ErpException("Có vụ việc không thuộc đơn vị đang làm việc.");
            if (pl.Length > 0 && await conn.ExecuteScalarAsync<int>("select count(*)::int from plants where company_id = @companyId and id = any(@pl)", new { companyId, pl }, tx) != pl.Length)
                throw new ErpException("Có nhà máy không thuộc đơn vị đang làm việc.");
            var before = await ScopeTextAsync(conn, tx, companyId, userId);
            await conn.ExecuteAsync("delete from user_data_scopes where company_id = @companyId and user_id = @userId", new { companyId, userId }, tx);
            var by = ctx.UserId();
            foreach (var id in w)
                await conn.ExecuteAsync("insert into user_data_scopes(company_id, user_id, warehouse_id, created_by) values (@companyId, @userId, @id, @by)", new { companyId, userId, id, by }, tx);
            foreach (var id in sc)
                await conn.ExecuteAsync("insert into user_data_scopes(company_id, user_id, stat_code_id, created_by) values (@companyId, @userId, @id, @by)", new { companyId, userId, id, by }, tx);
            foreach (var id in j)
                await conn.ExecuteAsync("insert into user_data_scopes(company_id, user_id, job_id, created_by) values (@companyId, @userId, @id, @by)", new { companyId, userId, id, by }, tx);
            foreach (var id in pl)
                await conn.ExecuteAsync("insert into user_data_scopes(company_id, user_id, plant_id, created_by) values (@companyId, @userId, @id, @by)", new { companyId, userId, id, by }, tx);
            var after = await ScopeTextAsync(conn, tx, companyId, userId);
            if (before != after)
                await Audit.WriteAsync(conn, tx, companyId, by, "data-scope", "user", userId, $"{u.Username}: {(before.Length == 0 ? "không giới hạn" : before)} → {(after.Length == 0 ? "không giới hạn" : after)}");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.SysAdmin);

        // ---------------- Quy tắc xung đột quyền ----------------
        g.MapGet("/sod/rules", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            await EnsureSeededAsync(conn, null, ctx.CompanyId());
            return Results.Ok(await conn.QueryAsync("""
                select r.id, r.code, r.name, r.perm_a, r.perm_b, r.risk, r.is_active, r.is_default, r.updated_at, u.full_name as updated_by_name
                from sod_rules r left join users u on u.id = r.updated_by where r.company_id = @companyId order by r.code
                """, new { companyId = ctx.CompanyId() }));
        }).RequirePerm(Perm.SysAdmin);

        g.MapPost("/sod/rules", async (HttpContext ctx, Db db, SodRuleInput i) => Results.Ok(new { id = await SaveRuleAsync(ctx, db, null, i) })).RequirePerm(Perm.SysAdmin);
        g.MapPut("/sod/rules/{id:int}", async (HttpContext ctx, Db db, int id, SodRuleInput i) => Results.Ok(new { id = await SaveRuleAsync(ctx, db, id, i) })).RequirePerm(Perm.SysAdmin);

        g.MapDelete("/sod/rules/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var code = await conn.ExecuteScalarAsync<string?>("delete from sod_rules where id = @id and company_id = @companyId returning code", new { id, companyId = ctx.CompanyId() })
                ?? throw new ErpException("Không tìm thấy quy tắc.", 404);
            await Audit.WriteAsync(conn, null, ctx.CompanyId(), ctx.UserId(), "delete", "sod-rule", id, code);
            return Results.Ok();
        }).RequirePerm(Perm.SysAdmin);

        // Nạp lại quy tắc mặc định còn thiếu (đã xoá) — không đổi quy tắc đang có.
        g.MapPost("/sod/rules/defaults", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var n = await SeedAsync(conn, null, ctx.CompanyId(), ctx.UserId());
            await Audit.WriteAsync(conn, null, ctx.CompanyId(), ctx.UserId(), "seed", "sod-rule", null, $"{n} quy tắc");
            return Results.Ok(new { added = n });
        }).RequirePerm(Perm.SysAdmin);

        // Báo cáo người dùng vi phạm (người dùng đang hoạt động được vào đơn vị; quản trị vi phạm mọi quy tắc đang bật).
        g.MapGet("/sod/report", async (HttpContext ctx, Db db) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await EnsureSeededAsync(conn, null, companyId);
            var rules = (await conn.QueryAsync<(int Id, string Code, string Name, string PermA, string PermB, string? Risk)>(
                "select id, code, name, perm_a, perm_b, risk from sod_rules where company_id = @companyId and is_active order by code", new { companyId })).ToList();
            var users = (await conn.QueryAsync<(int Id, string Username, string FullName, bool IsAdmin, string? RoleName, string[]? Perms)>("""
                select u.id, u.username, u.full_name, u.is_admin, r.name, r.permissions
                from users u left join roles r on r.id = u.role_id
                where u.is_active and (u.is_admin or exists(select 1 from user_companies uc where uc.user_id = u.id and uc.company_id = @companyId))
                order by u.username
                """, new { companyId })).ToList();
            var acc = (await conn.QueryAsync<(int Id, int RuleId, int UserId, string Reason, string Mitigation, DateTime? ExpiresOn, string AcceptedBy, DateTime AcceptedAt)>("""
                select a.id, a.rule_id, a.user_id, a.reason, a.mitigation, a.expires_on::timestamp, u.full_name, a.accepted_at
                from sod_acceptances a join users u on u.id = a.accepted_by where a.company_id = @companyId and a.revoked_at is null
                """, new { companyId })).ToDictionary(a => (a.RuleId, a.UserId));
            var today = DateTime.Today;
            var rows = new List<object>();
            foreach (var u in users)
                foreach (var c in SodRules.Evaluate(u.IsAdmin, u.Perms ?? [], rules.Select(r => (r.Code, r.Name, r.PermA, r.PermB, r.Risk))))
                {
                    var rule = rules.First(r => r.Code == c.Code);
                    acc.TryGetValue((rule.Id, u.Id), out var a);
                    var status = a.Id == 0 ? "open" : a.ExpiresOn is DateTime e && e.Date < today ? "expired" : "accepted";
                    rows.Add(new
                    {
                        user_id = u.Id, username = u.Username, full_name = u.FullName, is_admin = u.IsAdmin, role_name = u.RoleName,
                        rule_id = rule.Id, rule_code = c.Code, rule_name = c.Name, perm_a = c.PermA, perm_b = c.PermB, risk = c.Risk,
                        status, acceptance_id = a.Id == 0 ? (int?)null : a.Id, reason = a.Reason, mitigation = a.Mitigation,
                        expires_on = a.ExpiresOn, accepted_by_name = a.AcceptedBy, accepted_at = a.Id == 0 ? (DateTime?)null : a.AcceptedAt,
                    });
                }
            return Results.Ok(rows);
        }).RequirePerm(Perm.SysAdmin);

        g.MapPost("/sod/acceptances", async (HttpContext ctx, Db db, SodAcceptInput i) =>
        {
            var companyId = ctx.CompanyId();
            if ((i.Reason ?? "").Trim().Length < 10) throw new ErpException("Ghi lý do chấp nhận rủi ro (tối thiểu 10 ký tự).");
            if ((i.Mitigation ?? "").Trim().Length < 10) throw new ErpException("Ghi biện pháp kiểm soát bù đắp (tối thiểu 10 ký tự), ví dụ: kế toán trưởng soát xét chứng từ hằng tuần.");
            if (i.ExpiresOn is DateTime e && e.Date < DateTime.Today) throw new ErpException("Hạn chấp nhận không được trước hôm nay.");
            if (i.UserId == ctx.UserId()) throw new ErpException("Không tự chấp nhận rủi ro xung đột quyền của chính mình — nhờ quản trị khác.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var rule = await conn.QuerySingleOrDefaultAsync<(string Code, string PermA, string PermB)?>(
                "select code, perm_a, perm_b from sod_rules where id = @RuleId and company_id = @companyId and is_active", new { i.RuleId, companyId }, tx)
                ?? throw new ErpException("Không tìm thấy quy tắc đang bật.", 404);
            var u = await conn.QuerySingleOrDefaultAsync<(string Username, bool IsAdmin, string[]? Perms)?>("""
                select u.username, u.is_admin, r.permissions from users u left join roles r on r.id = u.role_id
                where u.id = @UserId and (u.is_admin or exists(select 1 from user_companies uc where uc.user_id = u.id and uc.company_id = @companyId))
                """, new { i.UserId, companyId }, tx) ?? throw new ErpException("Không tìm thấy người dùng của đơn vị.", 404);
            if (SodRules.Evaluate(u.IsAdmin, u.Perms ?? [], [(rule.Code, "", rule.PermA, rule.PermB, null)]).Count == 0)
                throw new ErpException("Người dùng không vi phạm quy tắc này.");
            await conn.ExecuteAsync("""
                update sod_acceptances set revoked_at = now(), revoked_by = @by, revoke_note = 'Thay bằng lần chấp nhận mới'
                where rule_id = @RuleId and user_id = @UserId and revoked_at is null
                """, new { i.RuleId, i.UserId, by = ctx.UserId() }, tx);
            var id = await conn.ExecuteScalarAsync<int>("""
                insert into sod_acceptances(company_id, rule_id, user_id, reason, mitigation, expires_on, accepted_by)
                values (@companyId, @RuleId, @UserId, @reason, @mitigation, @exp, @by) returning id
                """, new { companyId, i.RuleId, i.UserId, reason = i.Reason!.Trim(), mitigation = i.Mitigation!.Trim(), exp = i.ExpiresOn?.Date, by = ctx.UserId() }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "sod-accept", "user", i.UserId,
                $"{u.Username} × {rule.Code}{(i.ExpiresOn is DateTime x ? $" đến {x:dd'/'MM'/'yyyy}" : "")}: {i.Reason!.Trim()}");
            await tx.CommitAsync();
            return Results.Ok(new { id });
        }).RequirePerm(Perm.SysAdmin);

        g.MapPost("/sod/acceptances/{id:int}/revoke", async (HttpContext ctx, Db db, int id, SodRevokeInput i) =>
        {
            await using var conn = await db.OpenAsync();
            var r = await conn.QuerySingleOrDefaultAsync<(int UserId, string Code)?>("""
                update sod_acceptances a set revoked_at = now(), revoked_by = @by, revoke_note = @note
                from sod_rules r where r.id = a.rule_id and a.id = @id and a.company_id = @companyId and a.revoked_at is null
                returning a.user_id, r.code
                """, new { id, companyId = ctx.CompanyId(), by = ctx.UserId(), note = string.IsNullOrWhiteSpace(i.Note) ? null : i.Note.Trim() })
                ?? throw new ErpException("Không tìm thấy lần chấp nhận đang hiệu lực.", 404);
            await Audit.WriteAsync(conn, null, ctx.CompanyId(), ctx.UserId(), "sod-revoke", "user", r.UserId, $"{r.Code}: {i.Note}");
            return Results.Ok();
        }).RequirePerm(Perm.SysAdmin);

        // Cảnh báo trước khi lưu người dùng / vai trò (không theo đơn vị): quy tắc đang bật của các đơn vị liên quan mà bộ quyền sẽ vi phạm.
        api.MapGroup("").RequireAuthorization().RequirePerm(Perm.SysAdmin).MapPost("/sod/preview", async (Db db, SodPreviewInput i) =>
        {
            await using var conn = await db.OpenAsync();
            var perms = i.Permissions ?? (i.RoleId is int rid
                ? await conn.ExecuteScalarAsync<string[]?>("select permissions from roles where id = @rid", new { rid }) ?? []
                : []);
            return Results.Ok(await PreviewAsync(conn, i.IsAdmin, perms, i.CompanyIds));
        });
    }

    /// <summary>Quy tắc bị vi phạm theo từng đơn vị (companyIds null = mọi đơn vị đang hoạt động).</summary>
    internal static async Task<List<object>> PreviewAsync(IDbConnection conn, bool isAdmin, string[] perms, int[]? companyIds)
    {
        var companies = (await conn.QueryAsync<(int Id, string Code)>(
            "select id, code from companies where is_active and (@ids::int[] is null or id = any(@ids)) order by code", new { ids = companyIds })).ToList();
        var result = new List<object>();
        foreach (var c in companies)
        {
            await EnsureSeededAsync(conn, null, c.Id);
            var rules = await conn.QueryAsync<(string Code, string Name, string PermA, string PermB, string? Risk)>(
                "select code, name, perm_a, perm_b, risk from sod_rules where company_id = @id and is_active order by code", new { id = c.Id });
            foreach (var x in SodRules.Evaluate(isAdmin, perms, rules))
                result.Add(new { company_id = c.Id, company_code = c.Code, code = x.Code, name = x.Name, perm_a = x.PermA, perm_b = x.PermB, risk = x.Risk });
        }
        return result;
    }

    /// <summary>Nạp bộ quy tắc mặc định lần đầu đơn vị dùng (sau đó đơn vị tự sửa / xoá; nạp lại qua /sod/rules/defaults).</summary>
    internal static async Task EnsureSeededAsync(IDbConnection conn, IDbTransaction? tx, int companyId)
    {
        if (await conn.ExecuteScalarAsync<bool>("select sod_seeded from companies where id = @companyId", new { companyId }, tx)) return;
        await SeedAsync(conn, tx, companyId, null);
    }

    private static async Task<int> SeedAsync(IDbConnection conn, IDbTransaction? tx, int companyId, int? userId)
    {
        var n = 0;
        foreach (var r in SodRules.Defaults)
            n += await conn.ExecuteAsync("""
                insert into sod_rules(company_id, code, name, perm_a, perm_b, risk, is_default, updated_by)
                values (@companyId, @Code, @Name, @PermA, @PermB, @Risk, true, @userId) on conflict (company_id, code) do nothing
                """, new { companyId, r.Code, r.Name, r.PermA, r.PermB, r.Risk, userId }, tx);
        await conn.ExecuteAsync("update companies set sod_seeded = true where id = @companyId", new { companyId }, tx);
        return n;
    }

    private static async Task<int> SaveRuleAsync(HttpContext ctx, Db db, int? id, SodRuleInput i)
    {
        SodRules.Validate(i.Code, i.Name, i.PermA, i.PermB, Perm.All);
        var companyId = ctx.CompanyId();
        await using var conn = await db.OpenAsync();
        await EnsureSeededAsync(conn, null, companyId);
        var code = i.Code.Trim().ToUpperInvariant();
        if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from sod_rules where company_id = @companyId and code = @code and id <> coalesce(@id, 0))",
                new { companyId, code, id }))
            throw new ErpException($"Mã quy tắc {code} đã có.");
        // Cùng cặp quyền (không kể thứ tự) chỉ một quy tắc.
        if (await conn.ExecuteScalarAsync<bool>("""
                select exists(select 1 from sod_rules where company_id = @companyId and id <> coalesce(@id, 0)
                    and ((perm_a = @PermA and perm_b = @PermB) or (perm_a = @PermB and perm_b = @PermA)))
                """, new { companyId, id, i.PermA, i.PermB }))
            throw new ErpException("Đã có quy tắc cho cặp quyền này.");
        var args = new { companyId, id, code, name = i.Name.Trim(), i.PermA, i.PermB, risk = string.IsNullOrWhiteSpace(i.Risk) ? null : i.Risk.Trim(), i.IsActive, u = ctx.UserId() };
        int rid;
        if (id is null)
            rid = await conn.ExecuteScalarAsync<int>("""
                insert into sod_rules(company_id, code, name, perm_a, perm_b, risk, is_active, updated_by)
                values (@companyId, @code, @name, @PermA, @PermB, @risk, @IsActive, @u) returning id
                """, args);
        else
            rid = await conn.ExecuteScalarAsync<int?>("""
                update sod_rules set code = @code, name = @name, perm_a = @PermA, perm_b = @PermB, risk = @risk, is_active = @IsActive,
                    updated_by = @u, updated_at = now()
                where id = @id and company_id = @companyId returning id
                """, args) ?? throw new ErpException("Không tìm thấy quy tắc.", 404);
        await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), id is null ? "create" : "update", "sod-rule", rid,
            $"{code}: {i.PermA} + {i.PermB}{(i.IsActive ? "" : " (tắt)")}");
        return rid;
    }

    private static async Task<string> ScopeTextAsync(IDbConnection conn, IDbTransaction tx, int companyId, int userId)
        => await conn.ExecuteScalarAsync<string?>("""
            select string_agg(x, '; ' order by x) from (
                select 'kho ' || w.code as x from user_data_scopes s join warehouses w on w.id = s.warehouse_id where s.company_id = @companyId and s.user_id = @userId
                union all
                select 'mã thống kê ' || c.code from user_data_scopes s join stat_codes c on c.id = s.stat_code_id where s.company_id = @companyId and s.user_id = @userId
                union all
                select 'vụ việc ' || j.code from user_data_scopes s join jobs j on j.id = s.job_id where s.company_id = @companyId and s.user_id = @userId
                union all
                select 'nhà máy ' || p.code from user_data_scopes s join plants p on p.id = s.plant_id where s.company_id = @companyId and s.user_id = @userId
            ) t
            """, new { companyId, userId }, tx) ?? "";
}
