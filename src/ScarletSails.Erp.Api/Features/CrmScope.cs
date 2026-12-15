using System.Data;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>Người thao tác CRM: đơn vị, người dùng, có quyền crm.all (trợ lý AI chạy thử đề xuất không có HttpContext).</summary>
public sealed record CrmActor(int CompanyId, int UserId, bool All)
{
    public static CrmActor Of(HttpContext ctx) => new(ctx.CompanyId(), ctx.UserId(), ctx.User.HasPerm(Perm.CrmAll));
}

/// <summary>
/// Phạm vi xem dữ liệu CRM (227). crm.all (hoặc quản trị) → mọi bản ghi của đơn vị; không có → bản ghi do mình phụ trách và của thành viên các nhóm
/// mình làm trưởng nhóm; bản ghi chưa có người phụ trách → người tạo. Bản ghi ngoài phạm vi trả 404 như không có.
/// SQL: truyền @vis (int[] hoặc null) và @me; ghép điều kiện <see cref="Opp"/>, <see cref="Lead"/>, <see cref="Activity"/>.
/// </summary>
public static class CrmScope
{
    /// <summary>Người dùng mình được xem dữ liệu CRM; null = không giới hạn.</summary>
    public static Task<int[]?> VisibleAsync(IDbConnection conn, HttpContext ctx, IDbTransaction? tx = null)
        => VisibleAsync(conn, ctx.CompanyId(), ctx.UserId(), ctx.User.HasPerm(Perm.CrmAll), tx);

    /// <summary>Như trên, theo người dùng (trợ lý AI, tác vụ nền chạy bằng quyền người dùng).</summary>
    public static async Task<int[]?> VisibleAsync(IDbConnection conn, int companyId, int me, bool all, IDbTransaction? tx = null)
    {
        if (all) return null;
        var team = await conn.QueryAsync<int>("""
            select m.user_id from crm_team_members m join crm_teams t on t.id = m.team_id
            where t.company_id = @companyId and t.manager_id = @me and t.is_active
            """, new { companyId, me }, tx);
        return team.Append(me).Distinct().ToArray();
    }

    public const string Opp = "(@vis::int[] is null or o.owner_id = any(@vis) or (o.owner_id is null and o.created_by = @me))";
    public const string Lead = "(@vis::int[] is null or l.owner_id = any(@vis) or (l.owner_id is null and l.created_by = @me))";
    /// <summary>Hoạt động: người thực hiện trong phạm vi, hoặc gắn cơ hội / khách tiềm năng trong phạm vi.</summary>
    public const string Activity = """
        (@vis::int[] is null or a.user_id = any(@vis)
         or exists(select 1 from crm_opportunities xo where xo.id = a.opportunity_id and (xo.owner_id = any(@vis) or (xo.owner_id is null and xo.created_by = @me)))
         or exists(select 1 from crm_leads xl where xl.id = a.lead_id and (xl.owner_id = any(@vis) or (xl.owner_id is null and xl.created_by = @me))))
        """;

    private static async Task EnsureAsync(IDbConnection conn, CrmActor a, IDbTransaction? tx, string table, int id, string label)
    {
        var vis = await VisibleAsync(conn, a.CompanyId, a.UserId, a.All, tx);
        if (vis is null) return;
        var row = await conn.QuerySingleOrDefaultAsync<(int? Owner, int? CreatedBy)?>($"select owner_id, created_by from {table} where id = @id and company_id = @companyId",
            new { id, companyId = a.CompanyId }, tx);
        if (row is null || !CrmRules.CanSee(vis, row.Value.Owner, row.Value.CreatedBy, a.UserId))
            throw new ErpException($"Không tìm thấy {label}.", 404);
    }

    public static Task EnsureOppAsync(IDbConnection conn, HttpContext ctx, int id, IDbTransaction? tx = null) => EnsureOppAsync(conn, CrmActor.Of(ctx), id, tx);
    public static Task EnsureOppAsync(IDbConnection conn, CrmActor a, int id, IDbTransaction? tx = null)
        => EnsureAsync(conn, a, tx, "crm_opportunities", id, "cơ hội");

    public const string Case = "(@vis::int[] is null or c.owner_id = any(@vis) or (c.owner_id is null and c.created_by = @me))";

    public static Task EnsureCaseAsync(IDbConnection conn, HttpContext ctx, int id, IDbTransaction? tx = null) => EnsureCaseAsync(conn, CrmActor.Of(ctx), id, tx);
    public static Task EnsureCaseAsync(IDbConnection conn, CrmActor a, int id, IDbTransaction? tx = null)
        => EnsureAsync(conn, a, tx, "crm_cases", id, "phiếu yêu cầu");

    public static Task EnsureLeadAsync(IDbConnection conn, HttpContext ctx, int id, IDbTransaction? tx = null) => EnsureLeadAsync(conn, CrmActor.Of(ctx), id, tx);
    public static Task EnsureLeadAsync(IDbConnection conn, CrmActor a, int id, IDbTransaction? tx = null)
        => EnsureAsync(conn, a, tx, "crm_leads", id, "khách tiềm năng");

    public static Task EnsureActivityAsync(IDbConnection conn, HttpContext ctx, int id) => EnsureActivityAsync(conn, CrmActor.Of(ctx), id);
    public static async Task EnsureActivityAsync(IDbConnection conn, CrmActor a, int id, IDbTransaction? tx = null)
    {
        var vis = await VisibleAsync(conn, a.CompanyId, a.UserId, a.All, tx);
        if (vis is null) return;
        if (!await conn.ExecuteScalarAsync<bool>($"select exists(select 1 from crm_activities a where a.id = @id and a.company_id = @companyId and {Activity})",
                new { id, companyId = a.CompanyId, vis, me = a.UserId }, tx))
            throw new ErpException("Không tìm thấy hoạt động.", 404);
    }

    /// <summary>Người được giao (phụ trách / thực hiện) phải trong phạm vi của người giao — nhân viên không giao việc cho người ngoài nhóm mình.</summary>
    public static Task EnsureAssignableAsync(IDbConnection conn, HttpContext ctx, int? userId, IDbTransaction? tx = null)
        => EnsureAssignableAsync(conn, CrmActor.Of(ctx), userId, tx);
    public static async Task EnsureAssignableAsync(IDbConnection conn, CrmActor a, int? userId, IDbTransaction? tx = null)
    {
        if (userId is not int u) return;
        var vis = await VisibleAsync(conn, a.CompanyId, a.UserId, a.All, tx);
        if (vis is not null && !vis.Contains(u))
            throw new ErpException("Chỉ giao cho bản thân hoặc thành viên nhóm bạn làm trưởng nhóm (cần quyền xem mọi dữ liệu CRM để giao cho người khác).", 403);
    }
}
