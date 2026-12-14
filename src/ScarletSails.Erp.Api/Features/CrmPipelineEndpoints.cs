using System.Data;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// CRM — quy trình bán hàng + giai đoạn cấu hình được (226). Xem: crm.view; cấu hình: sys.admin (ảnh hưởng mọi người dùng CRM của đơn vị).
/// Mã giai đoạn lưu ở cơ hội; won / lost là hai giai đoạn kết thúc có sẵn trong mọi quy trình (đổi tên được, không xoá / tắt).
/// </summary>
public static class CrmPipelineEndpoints
{
    public sealed class Stage
    {
        public int Id { get; set; }
        public int PipelineId { get; set; }
        public string Code { get; set; } = "";
        public string Name { get; set; } = "";
        public string Kind { get; set; } = "open";
        public int Probability { get; set; }
        public int Sort { get; set; }
        public string? Color { get; set; }
        public int? StaleDays { get; set; }
        public bool IsActive { get; set; }
    }

    private static readonly (string Code, string Name, string Kind, int Prob, int Sort, string Color)[] Defaults =
    [
        ("new", "Mới", "open", 10, 1, "#8a948c"), ("qualified", "Đủ điều kiện", "open", 30, 2, "#5b7fa6"), ("proposal", "Đã báo giá", "open", 50, 3, "#4f8f88"),
        ("negotiation", "Thương lượng", "open", 75, 4, "#b8893a"), ("won", "Thành công", "won", 100, 90, "#3f8f4f"), ("lost", "Không thành", "lost", 0, 91, "#c0504d"),
    ];

    /// <summary>Quy trình mặc định của đơn vị; chưa có (đơn vị tạo sau 226) thì tạo với 6 giai đoạn như trước.</summary>
    public static async Task<int> EnsureDefaultAsync(IDbConnection conn, IDbTransaction? tx, int companyId)
    {
        if (await conn.ExecuteScalarAsync<int?>("select id from crm_pipelines where company_id = @companyId and is_default", new { companyId }, tx) is int id) return id;
        id = await conn.ExecuteScalarAsync<int>("""
            insert into crm_pipelines(company_id, code, name, is_default) values (@companyId, 'MD', 'Mặc định', true)
            on conflict (company_id, code) do update set is_default = true returning id
            """, new { companyId }, tx);
        foreach (var d in Defaults)
            await conn.ExecuteAsync("""
                insert into crm_stages(pipeline_id, code, name, kind, probability, sort, color) values (@id, @Code, @Name, @Kind, @Prob, @Sort, @Color)
                on conflict (pipeline_id, code) do nothing
                """, new { id, d.Code, d.Name, d.Kind, d.Prob, d.Sort, d.Color }, tx);
        return id;
    }

    public static Task<Stage?> StageAsync(IDbConnection conn, IDbTransaction? tx, int pipelineId, string code)
        => conn.QuerySingleOrDefaultAsync<Stage>("""
               select id as "Id", pipeline_id as "PipelineId", code as "Code", name as "Name", kind as "Kind", probability as "Probability", sort as "Sort",
                      color as "Color", stale_days as "StaleDays", is_active as "IsActive"
               from crm_stages where pipeline_id = @pipelineId and code = @code
               """, new { pipelineId, code }, tx);

    /// <summary>Giai đoạn mở đầu tiên của quy trình (cơ hội mới / chuyển từ lead).</summary>
    public static Task<Stage> FirstOpenAsync(IDbConnection conn, IDbTransaction? tx, int pipelineId)
        => conn.QueryFirstAsync<Stage>("""
               select id as "Id", pipeline_id as "PipelineId", code as "Code", name as "Name", kind as "Kind", probability as "Probability", sort as "Sort",
                      color as "Color", stale_days as "StaleDays", is_active as "IsActive"
               from crm_stages where pipeline_id = @pipelineId and kind = 'open' and is_active order by sort, id
               """, new { pipelineId }, tx);

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/crm").RequireAuthorization().CompanyScope();

        g.MapGet("/pipelines", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            await EnsureDefaultAsync(conn, null, ctx.CompanyId());
            var pipes = (await conn.QueryAsync("""
                select p.id, p.code, p.name, p.is_default, p.is_active, p.sort,
                       (select count(*) from crm_opportunities o where o.pipeline_id = p.id)::int as opportunities
                from crm_pipelines p where p.company_id = @companyId order by p.is_default desc, p.sort, p.id
                """, new { companyId = ctx.CompanyId() })).ToList();
            var stages = await conn.QueryAsync("""
                select s.id, s.pipeline_id, s.code, s.name, s.kind, s.probability, s.sort, s.color, s.stale_days, s.is_active,
                       (select count(*) from crm_opportunities o where o.pipeline_id = s.pipeline_id and o.stage = s.code)::int as opportunities
                from crm_stages s join crm_pipelines p on p.id = s.pipeline_id where p.company_id = @companyId order by s.sort, s.id
                """, new { companyId = ctx.CompanyId() });
            var byPipe = stages.GroupBy(s => (int)s.pipeline_id).ToDictionary(x => x.Key, x => x.ToList());
            return Results.Ok(pipes.Select(p => new
            {
                id = (int)p.id, code = (string)p.code, name = (string)p.name, is_default = (bool)p.is_default, is_active = (bool)p.is_active,
                opportunities = (int)p.opportunities, stages = byPipe.GetValueOrDefault((int)p.id) ?? [],
            }));
        }).RequirePerm(Perm.CrmView);

        g.MapPost("/pipelines", async (HttpContext ctx, Db db, PipelineInput input) =>
        {
            var i = CrmRules.ValidatePipeline(input, creating: true);
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await EnsureDefaultAsync(conn, tx, companyId);
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from crm_pipelines where company_id = @companyId and code = @Code)", new { companyId, i.Code }, tx))
                throw new ErpException($"Mã quy trình {i.Code} đã có.", 409);
            if (i.IsDefault) await conn.ExecuteAsync("update crm_pipelines set is_default = false where company_id = @companyId and is_default", new { companyId }, tx);
            var id = await conn.ExecuteScalarAsync<int>("""
                insert into crm_pipelines(company_id, code, name, is_default, is_active) values (@companyId, @Code, @Name, @IsDefault, @IsActive) returning id
                """, new { companyId, i.Code, i.Name, i.IsDefault, i.IsActive }, tx);
            // Quy trình mới: một giai đoạn mở + hai giai đoạn kết thúc (thêm giai đoạn sau).
            foreach (var d in Defaults.Where(d => d.Code is "new" or "won" or "lost"))
                await conn.ExecuteAsync("insert into crm_stages(pipeline_id, code, name, kind, probability, sort, color) values (@id, @Code, @Name, @Kind, @Prob, @Sort, @Color)",
                    new { id, d.Code, d.Name, d.Kind, d.Prob, d.Sort, d.Color }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "create", "crm_pipelines", id, $"{i.Code} — {i.Name}");
            await tx.CommitAsync();
            return Results.Ok(new { id });
        }).RequirePerm(Perm.SysAdmin);

        g.MapPut("/pipelines/{id:int}", async (HttpContext ctx, Db db, int id, PipelineInput input) =>
        {
            var i = CrmRules.ValidatePipeline(input, creating: false);
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var wasDefault = await conn.ExecuteScalarAsync<bool?>("select is_default from crm_pipelines where id = @id and company_id = @companyId", new { id, companyId }, tx)
                ?? throw new ErpException("Không tìm thấy quy trình.", 404);
            if (wasDefault && !i.IsDefault) throw new ErpException("Chọn quy trình mặc định khác thay vì bỏ chọn ở đây.");
            if (i.IsDefault && !wasDefault) await conn.ExecuteAsync("update crm_pipelines set is_default = false where company_id = @companyId and is_default", new { companyId }, tx);
            await conn.ExecuteAsync("update crm_pipelines set name = @Name, is_default = @IsDefault, is_active = @IsActive where id = @id", new { i.Name, i.IsDefault, i.IsActive, id }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "update", "crm_pipelines", id, i.Name);
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.SysAdmin);

        g.MapDelete("/pipelines/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var p = await conn.QuerySingleOrDefaultAsync<(bool IsDefault, long Opps)?>("""
                select is_default, (select count(*) from crm_opportunities o where o.pipeline_id = p.id) from crm_pipelines p where id = @id and company_id = @companyId
                """, new { id, companyId = ctx.CompanyId() }) ?? throw new ErpException("Không tìm thấy quy trình.", 404);
            if (p.IsDefault) throw new ErpException("Không xoá quy trình mặc định.", 409);
            if (p.Opps > 0) throw new ErpException($"Quy trình đang có {p.Opps} cơ hội — tắt quy trình thay vì xoá.", 409);
            await conn.ExecuteAsync("delete from crm_pipelines where id = @id", new { id });
            await Audit.WriteAsync(conn, null, ctx.CompanyId(), ctx.UserId(), "delete", "crm_pipelines", id);
            return Results.Ok();
        }).RequirePerm(Perm.SysAdmin);

        g.MapPost("/pipelines/{id:int}/stages", async (HttpContext ctx, Db db, int id, CrmStageInput input) =>
        {
            var i = CrmRules.ValidateStage(input, "open", creating: true);
            await using var conn = await db.OpenAsync();
            if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from crm_pipelines where id = @id and company_id = @companyId)", new { id, companyId = ctx.CompanyId() }))
                throw new ErpException("Không tìm thấy quy trình.", 404);
            if (await StageAsync(conn, null, id, i.Code!) is not null) throw new ErpException($"Mã giai đoạn {i.Code} đã có trong quy trình.", 409);
            var sid = await conn.ExecuteScalarAsync<int>("""
                insert into crm_stages(pipeline_id, code, name, kind, probability, sort, color, stale_days, is_active)
                values (@id, @Code, @Name, 'open', @Probability, @Sort, @Color, @StaleDays, @IsActive) returning id
                """, new { id, i.Code, i.Name, i.Probability, i.Sort, i.Color, i.StaleDays, i.IsActive });
            await Audit.WriteAsync(conn, null, ctx.CompanyId(), ctx.UserId(), "create", "crm_stages", sid, $"{i.Code} — {i.Name}");
            return Results.Ok(new { id = sid });
        }).RequirePerm(Perm.SysAdmin);

        g.MapPut("/stages/{id:int}", async (HttpContext ctx, Db db, int id, CrmStageInput input) =>
        {
            await using var conn = await db.OpenAsync();
            var cur = await conn.QuerySingleOrDefaultAsync<(string Kind, string Code, int PipelineId)?>("""
                select s.kind, s.code, s.pipeline_id from crm_stages s join crm_pipelines p on p.id = s.pipeline_id where s.id = @id and p.company_id = @companyId
                """, new { id, companyId = ctx.CompanyId() }) ?? throw new ErpException("Không tìm thấy giai đoạn.", 404);
            var i = CrmRules.ValidateStage(input with { Code = cur.Code }, cur.Kind, creating: false);
            if (!i.IsActive && cur.Kind == "open" && await conn.ExecuteScalarAsync<int>(
                    "select count(*) from crm_stages where pipeline_id = @PipelineId and kind = 'open' and is_active and id <> @id", new { cur.PipelineId, id }) == 0)
                throw new ErpException("Quy trình phải còn ít nhất một giai đoạn đang mở.");
            await conn.ExecuteAsync("""
                update crm_stages set name = @Name, probability = @Probability, sort = @Sort, color = @Color, stale_days = @StaleDays, is_active = @IsActive where id = @id
                """, new { i.Name, i.Probability, i.Sort, i.Color, i.StaleDays, i.IsActive, id });
            await Audit.WriteAsync(conn, null, ctx.CompanyId(), ctx.UserId(), "update", "crm_stages", id, i.Name);
            return Results.Ok();
        }).RequirePerm(Perm.SysAdmin);

        g.MapDelete("/stages/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var cur = await conn.QuerySingleOrDefaultAsync<(string Kind, string Code, int PipelineId, long Opps, long Open)?>("""
                select s.kind, s.code, s.pipeline_id,
                       (select count(*) from crm_opportunities o where o.pipeline_id = s.pipeline_id and o.stage = s.code),
                       (select count(*) from crm_stages x where x.pipeline_id = s.pipeline_id and x.kind = 'open' and x.is_active and x.id <> s.id)
                from crm_stages s join crm_pipelines p on p.id = s.pipeline_id where s.id = @id and p.company_id = @companyId
                """, new { id, companyId = ctx.CompanyId() }) ?? throw new ErpException("Không tìm thấy giai đoạn.", 404);
            if (cur.Kind != "open") throw new ErpException("Không xoá giai đoạn kết thúc (Thành công / Không thành).", 409);
            if (cur.Opps > 0) throw new ErpException($"Đang có {cur.Opps} cơ hội ở giai đoạn này — chuyển chúng sang giai đoạn khác hoặc tắt giai đoạn.", 409);
            if (cur.Open == 0) throw new ErpException("Quy trình phải còn ít nhất một giai đoạn đang mở.", 409);
            await conn.ExecuteAsync("delete from crm_stages where id = @id", new { id });
            await Audit.WriteAsync(conn, null, ctx.CompanyId(), ctx.UserId(), "delete", "crm_stages", id, cur.Code);
            return Results.Ok();
        }).RequirePerm(Perm.SysAdmin);

        // Thời gian trung bình ở mỗi giai đoạn (từ lịch sử chuyển giai đoạn) — tìm chỗ "tắc" của quy trình.
        g.MapGet("/stage-durations", async (HttpContext ctx, Db db, int? pipeline_id, int? months) =>
        {
            await using var conn = await db.OpenAsync();
            var pid = pipeline_id ?? await EnsureDefaultAsync(conn, null, ctx.CompanyId());
            var from = DateTime.UtcNow.AddMonths(-Math.Clamp(months ?? 12, 1, 60));
            var changes = await conn.QueryAsync<StageChange>("""
                select h.opportunity_id as "OpportunityId", h.from_stage as "FromStage", h.to_stage as "ToStage", h.changed_at as "ChangedAt"
                from crm_stage_history h join crm_opportunities o on o.id = h.opportunity_id
                where o.company_id = @companyId and o.pipeline_id = @pid and o.created_at >= @from order by h.opportunity_id, h.changed_at
                """, new { companyId = ctx.CompanyId(), pid, from });
            var d = CrmRules.StageDurations(changes, DateTime.UtcNow);
            return Results.Ok(d.Select(x => new { stage = x.Key, count = x.Value.Count, avg_days = x.Value.AvgDays }));
        }).RequirePerm(Perm.CrmView);
    }
}
