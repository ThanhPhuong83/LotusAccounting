using System.Data;
using Dapper;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Chi phí dở dang đầu kỳ theo đối tượng tập hợp chi phí (vụ việc / công trình / hợp đồng / đơn hàng) và khoản mục (621, 622, 623, 627) — số dư TK 154
/// tại ngày bắt đầu dùng phần mềm. Chỉ sửa khi chưa tính giá thành kỳ nào. Đối chiếu tổng theo TK với số dư đầu kỳ.
/// </summary>
public static class WipOpeningEndpoints
{
    private static readonly CrudSpec Spec = new("/wip-openings", "wip_openings", "dở dang đầu kỳ",
    [
        new("job_id", "Đối tượng tập hợp chi phí", FieldType.Int),
        new("account", "TK dở dang", Required: true, MaxLength: 20),
        new("material", "NVL trực tiếp (621)", FieldType.Decimal),
        new("labor", "Nhân công trực tiếp (622)", FieldType.Decimal),
        new("machine", "Máy thi công (623)", FieldType.Decimal),
        new("overhead", "Sản xuất chung (627)", FieldType.Decimal),
        new("note", "Ghi chú", MaxLength: 500),
    ],
    """
    select w.id, w.job_id, j.code as job_code, j.name as job_name, w.account, w.material, w.labor, w.machine, w.overhead,
           w.material + w.labor + w.machine + w.overhead as total, w.note
    from wip_openings w left join jobs j on j.id = w.job_id
    where w.company_id = @company_id order by w.account, j.code nulls first
    """, Validate);

    private static async Task Validate(IDbConnection conn, int companyId, Dictionary<string, object?> v)
    {
        await EnsureEditable(conn, companyId);
        foreach (var k in new[] { "material", "labor", "machine", "overhead" })
        {
            var a = v[k] as decimal? ?? 0;
            if (a < 0 || decimal.Round(a, 0) != a) throw new ErpException("Số tiền không âm, không có số lẻ.");
            v[k] = a;
        }
        if (new[] { "material", "labor", "machine", "overhead" }.Sum(k => (decimal)v[k]!) == 0) throw new ErpException("Chưa nhập số dở dang của khoản mục nào.");
        var acc = ((string)v["account"]!).Trim();
        v["account"] = acc;
        if (!acc.StartsWith("154") || !await conn.ExecuteScalarAsync<bool>("""
                select exists(select 1 from accounts a where a.company_id = @companyId and a.code = @acc and a.is_active
                              and not exists(select 1 from accounts c where c.company_id = a.company_id and c.parent_code = a.code))
                """, new { companyId, acc }))
            throw new ErpException($"TK dở dang {acc} phải là TK 154 chi tiết.");
        if (v["job_id"] is int jid && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from jobs where id = @jid and company_id = @companyId)", new { jid, companyId }))
            throw new ErpException("Đối tượng tập hợp chi phí không thuộc đơn vị đang làm việc.");
        var id = v.TryGetValue("id", out var x) ? x as int? : null;
        if (await conn.ExecuteScalarAsync<bool>("""
                select exists(select 1 from wip_openings where company_id = @companyId and coalesce(job_id, 0) = coalesce(@job, 0) and account = @acc and id <> coalesce(@id, 0))
                """, new { companyId, job = v["job_id"] as int?, acc, id }))
            throw new ErpException("Đối tượng này đã khai báo dở dang đầu kỳ trên TK này — sửa dòng đã có.", 409);
    }

    private static async Task EnsureEditable(IDbConnection conn, int companyId)
    {
        if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from period_jobs where company_id = @companyId and job = 'costing')", new { companyId }))
            throw new ErpException("Đã tính giá thành ít nhất một kỳ — không sửa dở dang đầu kỳ (huỷ các kỳ đã tính giá thành trước).", 409);
    }

    /// <summary>Tổng dở dang đầu kỳ khai báo theo TK so với số dư đầu kỳ TK 154x.</summary>
    internal static async Task<IEnumerable<dynamic>> CheckAsync(IDbConnection conn, int companyId)
        => await conn.QueryAsync("""
            with w as (select account, sum(material + labor + machine + overhead) as declared, count(*)::int as objects
                       from wip_openings where company_id = @companyId group by account),
                 b as (select account, sum(debit - credit) as balance from opening_balances where company_id = @companyId and account like '154%' group by account)
            select coalesce(w.account, b.account) as account, coalesce(w.objects, 0) as objects, coalesce(w.declared, 0) as declared,
                   coalesce(b.balance, 0) as balance, coalesce(w.declared, 0) = coalesce(b.balance, 0) as matched
            from w full join b on b.account = w.account
            where exists(select 1 from wip_openings where company_id = @companyId)
            order by 1
            """, new { companyId });

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/wip-openings").RequireAuthorization().CompanyScope();
        g.MapGet("", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync(Spec.ListSql, new { company_id = ctx.CompanyId() }));
        }).RequirePerm(Perm.CatView);
        g.MapGet("/check", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var companyId = ctx.CompanyId();
            return Results.Ok(new
            {
                rows = await CheckAsync(conn, companyId),
                locked = await conn.ExecuteScalarAsync<bool>("select exists(select 1 from period_jobs where company_id = @companyId and job = 'costing')", new { companyId }),
            });
        }).RequirePerm(Perm.CatView);
        g.MapPost("", async (HttpContext ctx, Db db, System.Text.Json.JsonElement body) =>
        {
            var companyId = ctx.CompanyId();
            var v = SimpleCrud.Read(Spec, body);
            await using var conn = await db.OpenAsync();
            await Validate(conn, companyId, v);
            var id = await conn.ExecuteScalarAsync<int>("""
                insert into wip_openings(company_id, job_id, account, material, labor, machine, overhead, note)
                values (@company_id, @job_id, @account, @material, @labor, @machine, @overhead, @note) returning id
                """, new DynamicParameters(v).With("company_id", companyId));
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "create", "wip_openings", id);
            return Results.Ok(new { id });
        }).RequirePerm(Perm.CatEdit);
        g.MapPut("/{id:int}", async (HttpContext ctx, Db db, int id, System.Text.Json.JsonElement body) =>
        {
            var companyId = ctx.CompanyId();
            var v = SimpleCrud.Read(Spec, body);
            await using var conn = await db.OpenAsync();
            v["id"] = id;
            await Validate(conn, companyId, v);
            var n = await conn.ExecuteAsync("""
                update wip_openings set job_id = @job_id, account = @account, material = @material, labor = @labor, machine = @machine, overhead = @overhead,
                       note = @note where id = @id and company_id = @company_id
                """, new DynamicParameters(v).With("company_id", companyId));
            if (n == 0) throw new ErpException("Không tìm thấy dòng dở dang đầu kỳ.", 404);
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "update", "wip_openings", id);
            return Results.Ok(new { id });
        }).RequirePerm(Perm.CatEdit);
        g.MapDelete("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await EnsureEditable(conn, companyId);
            var n = await conn.ExecuteAsync("delete from wip_openings where id = @id and company_id = @companyId", new { id, companyId });
            if (n == 0) throw new ErpException("Không tìm thấy dòng dở dang đầu kỳ.", 404);
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "delete", "wip_openings", id);
            return Results.Ok();
        }).RequirePerm(Perm.CatEdit);
    }

    private static DynamicParameters With(this DynamicParameters p, string name, object value)
    {
        p.Add(name, value);
        return p;
    }
}
