using Dapper;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record CrmTeamInput(string? Name, int ManagerId, List<int>? MemberIds, bool IsActive = true);
/// <summary>Chuyển giao toàn bộ khách đang theo của một người (nghỉ việc / đổi tuyến): cơ hội đang mở, khách tiềm năng chưa chuyển, việc chưa xong.</summary>
public sealed record CrmTransferInput(int FromUserId, int ToUserId);

/// <summary>CRM — nhóm bán hàng (trưởng nhóm thấy dữ liệu của thành viên) và chuyển giao khách (227). Quyền crm.all.</summary>
public static class CrmTeamEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/crm").RequireAuthorization().CompanyScope();

        g.MapGet("/teams", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var teams = await conn.QueryAsync("""
                select t.id, t.name, t.manager_id, u.full_name as manager_name, t.is_active from crm_teams t join users u on u.id = t.manager_id
                where t.company_id = @companyId order by t.name
                """, new { companyId = ctx.CompanyId() });
            var members = (await conn.QueryAsync<(int TeamId, int UserId, string Name)>("""
                select m.team_id, m.user_id, u.full_name from crm_team_members m join crm_teams t on t.id = m.team_id join users u on u.id = m.user_id
                where t.company_id = @companyId order by u.full_name
                """, new { companyId = ctx.CompanyId() })).ToList();
            return Results.Ok(teams.Select(t => new
            {
                id = (int)t.id, name = (string)t.name, manager_id = (int)t.manager_id, manager_name = (string)t.manager_name, is_active = (bool)t.is_active,
                members = members.Where(m => m.TeamId == (int)t.id).Select(m => new { id = m.UserId, name = m.Name }),
            }));
        }).RequirePerm(Perm.CrmView);

        g.MapPost("/teams", async (HttpContext ctx, Db db, CrmTeamInput i) => Results.Ok(new { id = await SaveAsync(ctx, db, null, i) })).RequirePerm(Perm.CrmAll);
        g.MapPut("/teams/{id:int}", async (HttpContext ctx, Db db, int id, CrmTeamInput i) => Results.Ok(new { id = await SaveAsync(ctx, db, id, i) })).RequirePerm(Perm.CrmAll);

        g.MapDelete("/teams/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var name = await conn.ExecuteScalarAsync<string?>("delete from crm_teams where id = @id and company_id = @companyId returning name", new { id, companyId = ctx.CompanyId() })
                ?? throw new ErpException("Không tìm thấy nhóm.", 404);
            await Audit.WriteAsync(conn, null, ctx.CompanyId(), ctx.UserId(), "delete", "crm_teams", id, name);
            return Results.Ok();
        }).RequirePerm(Perm.CrmAll);

        g.MapPost("/transfer", async (HttpContext ctx, Db db, CrmTransferInput i) =>
        {
            if (i.FromUserId == i.ToUserId) throw new ErpException("Chọn hai người khác nhau.");
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            if (!await CrmEndpoints.UserInCompany(conn, null, i.ToUserId, companyId))
                throw new ErpException("Người nhận phải là người dùng đang hoạt động, được vào đơn vị này.");
            await using var tx = await conn.BeginTransactionAsync();
            var p = new { companyId, i.FromUserId, i.ToUserId };
            var opps = await conn.ExecuteAsync("""
                update crm_opportunities set owner_id = @ToUserId, updated_at = now() where company_id = @companyId and owner_id = @FromUserId and stage not in ('won', 'lost')
                """, p, tx);
            var leads = await conn.ExecuteAsync("""
                update crm_leads set owner_id = @ToUserId, updated_at = now() where company_id = @companyId and owner_id = @FromUserId and status <> 'converted'
                """, p, tx);
            var acts = await conn.ExecuteAsync("""
                update crm_activities set user_id = @ToUserId, reminded_at = null where company_id = @companyId and user_id = @FromUserId and not done
                """, p, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "transfer", "crm", null,
                $"#{i.FromUserId} → #{i.ToUserId}: {opps} cơ hội, {leads} khách tiềm năng, {acts} việc");
            await tx.CommitAsync();
            return Results.Ok(new { opportunities = opps, leads, activities = acts });
        }).RequirePerm(Perm.CrmAll);
    }

    private static async Task<int> SaveAsync(HttpContext ctx, Db db, int? id, CrmTeamInput i)
    {
        var companyId = ctx.CompanyId();
        var name = (i.Name ?? "").Trim();
        if (name.Length is 0 or > 100) throw new ErpException("Tên nhóm 1–100 ký tự.");
        var members = (i.MemberIds ?? []).Distinct().Where(m => m != i.ManagerId).ToArray();
        if (members.Length > 500) throw new ErpException("Tối đa 500 thành viên mỗi nhóm.");
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        foreach (var u in members.Prepend(i.ManagerId))
            if (!await CrmEndpoints.UserInCompany(conn, tx, u, companyId))
                throw new ErpException($"Người dùng #{u} không hoạt động hoặc không vào được đơn vị này.");
        if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from crm_teams where company_id = @companyId and name = @name and id is distinct from @id)",
                new { companyId, name, id }, tx))
            throw new ErpException($"Đã có nhóm \"{name}\".", 409);
        if (id is null)
            id = await conn.ExecuteScalarAsync<int>("insert into crm_teams(company_id, name, manager_id, is_active) values (@companyId, @name, @ManagerId, @IsActive) returning id",
                new { companyId, name, i.ManagerId, i.IsActive }, tx);
        else if (await conn.ExecuteAsync("update crm_teams set name = @name, manager_id = @ManagerId, is_active = @IsActive where id = @id and company_id = @companyId",
                     new { name, i.ManagerId, i.IsActive, id, companyId }, tx) == 0)
            throw new ErpException("Không tìm thấy nhóm.", 404);
        await conn.ExecuteAsync("delete from crm_team_members where team_id = @id and user_id <> all(@members)", new { id, members }, tx);
        await conn.ExecuteAsync("insert into crm_team_members(team_id, user_id) select @id, unnest(@members) on conflict do nothing", new { id, members }, tx);
        await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "save", "crm_teams", id, $"{name}: trưởng nhóm #{i.ManagerId}, {members.Length} thành viên");
        await tx.CommitAsync();
        return id.Value;
    }
}
