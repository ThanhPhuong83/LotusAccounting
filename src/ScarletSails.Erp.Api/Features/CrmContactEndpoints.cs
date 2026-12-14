using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>CRM — danh bạ người liên hệ của đối tượng (224). Xem: crm.view; thêm / sửa / xoá: crm.edit. Một đối tượng có tối đa một người liên hệ chính.</summary>
public static class CrmContactEndpoints
{
    private const string Select = """
        select c.id, c.partner_id, p.code as partner_code, p.name as partner_name, c.full_name, c.title, c.department, c.phone, c.mobile, c.email,
               c.birthday::timestamp as birthday, c.decision_role, c.is_primary, c.is_active, c.note, c.created_at, c.updated_at,
               (select count(*) from crm_opportunities o where o.contact_id = c.id)::int as opportunities,
               (select max(coalesce(a.due_at, a.created_at)) from crm_activities a where a.contact_id = c.id) as last_activity
        from crm_contacts c join partners p on p.id = c.partner_id
        """;

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/crm/contacts").RequireAuthorization().CompanyScope();

        g.MapGet("", async (HttpContext ctx, Db db, int? partner_id, string? q, bool? active) =>
        {
            await using var conn = await db.OpenAsync();
            var rows = await conn.QueryAsync($"""
                {Select}
                where c.company_id = @companyId and (@partner_id::int is null or c.partner_id = @partner_id) and (@active::boolean is null or c.is_active = @active)
                  and (@q::text is null or c.full_name ilike '%' || @q || '%' or p.name ilike '%' || @q || '%' or p.code ilike '%' || @q || '%'
                       or coalesce(c.email, '') ilike '%' || @q || '%' or regexp_replace(coalesce(c.phone, '') || ' ' || coalesce(c.mobile, ''), '\D', '', 'g') like '%' || regexp_replace(@q, '\D', '', 'g') || '%' and regexp_replace(@q, '\D', '', 'g') <> '')
                order by p.code, c.is_primary desc, c.full_name limit 5000
                """, new { companyId = ctx.CompanyId(), partner_id, active, q = string.IsNullOrWhiteSpace(q) ? null : q.Trim() });
            return Results.Ok(new { rows, roles = CrmRules.DecisionRoles.Select(r => new { code = r.Key, label = r.Value }) });
        }).RequirePerm(Perm.CrmView);

        g.MapPost("", async (HttpContext ctx, Db db, ContactInput input) => Results.Ok(new { id = await SaveAsync(ctx, db, null, input) })).RequirePerm(Perm.CrmEdit);
        g.MapPut("/{id:int}", async (HttpContext ctx, Db db, int id, ContactInput input) => Results.Ok(new { id = await SaveAsync(ctx, db, id, input) })).RequirePerm(Perm.CrmEdit);

        g.MapDelete("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var name = await conn.ExecuteScalarAsync<string?>("delete from crm_contacts where id = @id and company_id = @companyId returning full_name",
                new { id, companyId = ctx.CompanyId() }) ?? throw new ErpException("Không tìm thấy người liên hệ.", 404);
            await Audit.WriteAsync(conn, null, ctx.CompanyId(), ctx.UserId(), "delete", "crm_contacts", id, name);
            return Results.Ok();
        }).RequirePerm(Perm.CrmEdit);
    }

    private static async Task<int> SaveAsync(HttpContext ctx, Db db, int? id, ContactInput input)
    {
        var companyId = ctx.CompanyId();
        var i = CrmRules.ValidateContact(input, DateTime.Today);
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from partners where id = @PartnerId and company_id = @companyId)", new { i.PartnerId, companyId }, tx))
            throw new ErpException("Đối tượng không thuộc đơn vị đang làm việc.");
        // Người liên hệ chính: một người mỗi đối tượng — chọn người này thì bỏ chọn người cũ.
        if (i.IsPrimary)
            await conn.ExecuteAsync("update crm_contacts set is_primary = false, updated_at = now() where partner_id = @PartnerId and is_primary and id is distinct from @id",
                new { i.PartnerId, id }, tx);
        var isNew = id is null;
        var p = new
        {
            id, companyId, i.PartnerId, i.FullName, i.Title, i.Department, i.Phone, i.Mobile, i.Email, i.Birthday, i.DecisionRole, i.IsPrimary, i.IsActive, i.Note,
            by = ctx.UserId(),
        };
        if (id is null)
            id = await conn.ExecuteScalarAsync<int>("""
                insert into crm_contacts(company_id, partner_id, full_name, title, department, phone, mobile, email, birthday, decision_role, is_primary, is_active, note, created_by)
                values (@companyId, @PartnerId, @FullName, @Title, @Department, @Phone, @Mobile, @Email, @Birthday, @DecisionRole, @IsPrimary, @IsActive, @Note, @by) returning id
                """, p, tx);
        else if (await conn.ExecuteAsync("""
                update crm_contacts set partner_id = @PartnerId, full_name = @FullName, title = @Title, department = @Department, phone = @Phone, mobile = @Mobile,
                    email = @Email, birthday = @Birthday, decision_role = @DecisionRole, is_primary = @IsPrimary, is_active = @IsActive, note = @Note, updated_at = now()
                where id = @id and company_id = @companyId
                """, p, tx) == 0)
            throw new ErpException("Không tìm thấy người liên hệ.", 404);
        await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), isNew ? "create" : "save", "crm_contacts", id, i.FullName);
        await tx.CommitAsync();
        return id.Value;
    }

    /// <summary>Người liên hệ phải thuộc đúng đối tượng (cơ hội / hoạt động gắn người liên hệ của khách đó).</summary>
    public static async Task EnsureContactAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, int companyId, int? contactId, int? partnerId)
    {
        if (contactId is not int cid) return;
        var owner = await conn.ExecuteScalarAsync<int?>("select partner_id from crm_contacts where id = @cid and company_id = @companyId", new { cid, companyId }, tx)
            ?? throw new ErpException("Người liên hệ không thuộc đơn vị đang làm việc.");
        if (partnerId is int pid && owner != pid) throw new ErpException("Người liên hệ không thuộc khách hàng đã chọn.");
        if (partnerId is null) throw new ErpException("Chọn khách hàng trước khi chọn người liên hệ.");
    }
}
