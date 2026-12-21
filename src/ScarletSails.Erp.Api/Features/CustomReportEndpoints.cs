using System.Data;
using System.Text.Json;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Báo cáo tự thiết kế (203): người có quyền report.design lưu thiết kế (nhóm, lọc, cột, cột tự tính) trên một báo cáo phân tích có sẵn.
/// Chạy / kiểm tra / xuất ở /report-engine/custom/&lt;id&gt;/run|check|xlsx — quyền xem / xuất số liệu luôn theo báo cáo nguồn (cấu hình Trung tâm báo cáo),
/// thêm giới hạn vai trò riêng của báo cáo tự thiết kế (role_ids). Xuất ghi nhật ký xuất dưới mã báo cáo nguồn. Chỉ xuất Excel trực tiếp (không xuất nền / hẹn giờ).
/// </summary>
public static class CustomReportEndpoints
{
    public sealed class Row
    {
        public int Id { get; set; }
        public string SourceCode { get; set; } = "";
        public string Name { get; set; } = "";
        public string? Description { get; set; }
        public string Definition { get; set; } = "{}";
        public int[]? RoleIds { get; set; }
        public bool Active { get; set; }
        public int? CreatedBy { get; set; }
        public string? CreatedByName { get; set; }
        public DateTime UpdatedAt { get; set; }
    }

    public sealed record Input(string? SourceCode, string? Name, string? Description, CustomReportLayout? Definition, int[]? RoleIds, bool Active = true);

    private const string Select = """
        select c.id as Id, c.source_code as SourceCode, c.name as Name, c.description as Description, c.definition::text as Definition, c.role_ids as RoleIds,
               c.active as Active, c.created_by as CreatedBy, u.full_name as CreatedByName, c.updated_at as UpdatedAt
        from custom_reports c left join users u on u.id = c.created_by
        """;

    public static CustomReportLayout Layout(Row row)
        => JsonSerializer.Deserialize<CustomReportLayout>(row.Definition, CustomReportRules.Json) ?? throw new ErpException("Thiết kế báo cáo hỏng.");

    /// <summary>Báo cáo đã dựng + quyền của người đang xem; không xem được → 403/404 (báo cáo tắt chỉ người thiết kế mở được).</summary>
    public sealed record Loaded(Row Row, EngineReport Source, EngineReport Report, CustomReportLayout Layout, ReportAccess Access);

    public static async Task<Loaded> LoadAsync(IDbConnection conn, HttpContext ctx, int id)
    {
        var row = await conn.QuerySingleOrDefaultAsync<Row>(Select + " where c.company_id = @companyId and c.id = @id", new { companyId = ctx.CompanyId(), id })
            ?? throw new ErpException("Không có báo cáo tự thiết kế này.", 404);
        var source = ReportEngineSources.Find(row.SourceCode) ?? throw new ErpException("Báo cáo nguồn không còn.", 404);
        var acc = await AccessAsync(conn, ctx, row, source);
        if (!acc.CanView) throw new ErpException(acc.Reason ?? "Không có quyền xem báo cáo này.", 403);
        var layout = Layout(row);
        return new(row, source, CustomReportRules.Build(source, row.Id, row.Name, row.Description, layout), layout, acc);
    }

    private static async Task<ReportAccess> AccessAsync(IDbConnection conn, HttpContext ctx, Row row, EngineReport source, int? roleId = null)
    {
        var def = ReportCatalog.Find(source.Code);
        if (def is null) return new(false, false, "Báo cáo nguồn không có trong danh mục.");
        var user = ctx.User;
        if (!row.Active && !user.HasPerm(Perm.ReportDesign)) return new(false, false, "Báo cáo tự thiết kế đã tắt.");
        var acc = (await ReportGate.AccessAsync(conn, ctx.CompanyId(), ctx.UserId(), user, [def]))[def.Code];
        if (!acc.CanView || user.IsAdmin() || row.RoleIds is null || row.CreatedBy == ctx.UserId()) return acc;
        roleId ??= await conn.ExecuteScalarAsync<int?>("select role_id from users where id = @id", new { id = ctx.UserId() });
        return roleId is { } r && row.RoleIds.Contains(r) ? acc : new(false, false, "Báo cáo tự thiết kế này chỉ dành cho vai trò được chọn.");
    }

    /// <summary>Cột hiện mặc định của thiết kế (khi người dùng chưa chọn cột riêng): ẩn cột không có trong danh sách, theo thứ tự đã chọn.</summary>
    public static (string[] Hidden, string[] Order) DefaultColumns(EngineReport r, CustomReportLayout l)
    {
        if (l.Columns is not { Length: > 0 } cols) return ([], []);
        var all = new[] { "label" }.Concat(r.Detail.Select(c => c.Code)).Concat(r.Measures.Select(m => m.Code));
        return (all.Where(c => !cols.Contains(c)).ToArray(), cols);
    }

    private static object Item(Row x, EngineReport? source, ReportAccess acc) => new
    {
        x.Id, code = CustomReportRules.Code(x.Id), x.Name, x.Description, source_code = x.SourceCode, source_title = source?.Title, role_ids = x.RoleIds, x.Active,
        created_by = x.CreatedBy, created_by_name = x.CreatedByName, updated_at = x.UpdatedAt, can_export = acc.CanExport,
    };

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/custom-reports").RequireAuthorization().CompanyScope().RequirePerm(Perm.ReportView);

        // Danh sách báo cáo tự thiết kế người dùng xem được (người thiết kế thấy cả báo cáo tắt).
        g.MapGet("/", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var rows = await conn.QueryAsync<Row>(Select + " where c.company_id = @companyId order by c.name", new { companyId = ctx.CompanyId() });
            var roleId = await conn.ExecuteScalarAsync<int?>("select role_id from users where id = @id", new { id = ctx.UserId() });
            var list = new List<object>();
            foreach (var x in rows)
            {
                var source = ReportEngineSources.Find(x.SourceCode);
                if (source is null) continue;
                var acc = await AccessAsync(conn, ctx, x, source, roleId);
                if (acc.CanView) list.Add(Item(x, source, acc));
            }
            return Results.Ok(new { items = list, can_design = ctx.User.HasPerm(Perm.ReportDesign) });
        });

        // Nguồn số liệu dùng được để thiết kế: báo cáo phân tích người thiết kế xem được, kèm chỉ tiêu dùng trong công thức.
        g.MapGet("/sources", async (HttpContext ctx, Db db) =>
        {
            var defs = ReportEngineSources.All.Select(r => ReportCatalog.Find(r.Code)).OfType<ReportDef>().Where(d => ctx.User.HasPerm(d.Perm)).ToList();
            await using var conn = await db.OpenAsync();
            var acc = await ReportGate.AccessAsync(conn, ctx.CompanyId(), ctx.UserId(), ctx.User, defs);
            var roles = await conn.QueryAsync("select id, name from roles order by name");
            return Results.Ok(new
            {
                sources = ReportEngineSources.All.Where(r => acc.TryGetValue(r.Code, out var a) && a.CanView)
                    .Select(r => new { def = ReportEngineEndpoints.Describe(r), formula_codes = CustomReportRules.FormulaCodes(r).Order() }),
                roles, max_formulas = CustomReportRules.MaxFormulas,
            });
        }).RequirePerm(Perm.ReportDesign);

        // Một báo cáo: khai báo đã dựng (như /report-engine/defs) + thiết kế + tham số mặc định khi mở.
        g.MapGet("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var x = await LoadAsync(conn, ctx, id);
            return Results.Ok(new
            {
                item = Item(x.Row, x.Source, x.Access), def = ReportEngineEndpoints.Describe(x.Report), definition = x.Layout,
                args = CustomReportRules.Args(x.Layout), can_export = x.Access.CanExport,
            });
        });

        g.MapPost("/", async (HttpContext ctx, Db db, Input input) =>
        {
            await using var conn = await db.OpenAsync();
            var (source, layout) = await ValidateAsync(conn, ctx, input);
            var id = await conn.ExecuteScalarAsync<int>("""
                insert into custom_reports(company_id, source_code, name, description, definition, role_ids, active, created_by)
                values (@companyId, @source, @name, @description, @definition::jsonb, @roleIds, @active, @userId) returning id
                """, new
            {
                companyId = ctx.CompanyId(), source = source.Code, name = input.Name!.Trim(), description = Trim(input.Description),
                definition = JsonSerializer.Serialize(layout, CustomReportRules.Json), roleIds = RoleIds(input.RoleIds), active = input.Active, userId = ctx.UserId(),
            });
            return Results.Ok(new { id, code = CustomReportRules.Code(id) });
        }).RequirePerm(Perm.ReportDesign);

        g.MapPut("/{id:int}", async (HttpContext ctx, Db db, int id, Input input) =>
        {
            await using var conn = await db.OpenAsync();
            await LoadAsync(conn, ctx, id);
            var (source, layout) = await ValidateAsync(conn, ctx, input, id);
            await conn.ExecuteAsync("""
                update custom_reports set source_code = @source, name = @name, description = @description, definition = @definition::jsonb, role_ids = @roleIds,
                    active = @active, updated_at = now()
                where id = @id and company_id = @companyId
                """, new
            {
                id, companyId = ctx.CompanyId(), source = source.Code, name = input.Name!.Trim(), description = Trim(input.Description),
                definition = JsonSerializer.Serialize(layout, CustomReportRules.Json), roleIds = RoleIds(input.RoleIds), active = input.Active,
            });
            return Results.Ok(new { id, code = CustomReportRules.Code(id) });
        }).RequirePerm(Perm.ReportDesign);

        g.MapDelete("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            await LoadAsync(conn, ctx, id);
            await conn.ExecuteAsync("delete from report_column_prefs where report_code = @code", new { code = CustomReportRules.Code(id) });
            await conn.ExecuteAsync("delete from custom_reports where id = @id and company_id = @companyId", new { id, companyId = ctx.CompanyId() });
            return Results.Ok(new { id });
        }).RequirePerm(Perm.ReportDesign);

        // Chạy như báo cáo có sẵn — đường dẫn /report-engine/custom/<id>/… để màn hình báo cáo phân tích dùng chung mã "custom/<id>".
        var e = api.MapGroup("/report-engine/custom").RequireAuthorization().CompanyScope().RequirePerm(Perm.ReportView);
        e.MapGet("/{id:int}/run", async (HttpContext ctx, Db db, int id) =>
        {
            Loaded x;
            await using (var conn = await db.OpenAsync()) x = await LoadAsync(conn, ctx, id);
            return await ReportEngineEndpoints.RunAsync(ctx, db, x.Report, false);
        });
        e.MapGet("/{id:int}/check", async (HttpContext ctx, Db db, PeriodEndService pe, int id) =>
        {
            Loaded x;
            await using (var conn = await db.OpenAsync()) x = await LoadAsync(conn, ctx, id);
            return await ReportEngineEndpoints.CheckAsync(ctx, db, pe, x.Report);
        });
        e.MapPost("/{id:int}/xlsx", async (HttpContext ctx, Db db, int id) =>
        {
            Loaded x;
            await using (var c0 = await db.OpenAsync()) x = await LoadAsync(c0, ctx, id);
            if (!x.Access.CanExport)
                return Results.Json(new { message = ReportAccessRules.DeniedMessage(x.Access, true), code = "report_denied" }, statusCode: 403);
            // Xuất tự mở kết nối: không giữ kết nối trong lúc xuất.
            var result = await ReportEngineEndpoints.XlsxAsync(ctx, db, x.Report, null);
            await using var conn = await db.OpenAsync();
            await conn.ExecuteAsync("""
                insert into report_usage(company_id, user_id, report_code, action, detail) values (@companyId, @userId, @code, 'export', @detail)
                """, new { companyId = ctx.CompanyId(), userId = ctx.UserId(), code = x.Source.Code, detail = $"/report-engine/custom/{id}/xlsx · {Cut(x.Row.Name, 200)}" });
            return result;
        });
    }

    private static string Cut(string s, int n) => s.Length > n ? s[..n] : s;
    private static string? Trim(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim() is var t && t.Length > 500 ? t[..500] : s.Trim();
    private static int[]? RoleIds(int[]? ids) => ids is { Length: > 0 } ? ids.Distinct().Order().ToArray() : null;

    private static async Task<(EngineReport Source, CustomReportLayout Layout)> ValidateAsync(IDbConnection conn, HttpContext ctx, Input input, int? id = null)
    {
        var source = ReportEngineSources.Find(input.SourceCode?.Trim() ?? "") ?? throw new ErpException("Chọn báo cáo nguồn.");
        var def = ReportCatalog.Find(source.Code)!;
        var acc = (await ReportGate.AccessAsync(conn, ctx.CompanyId(), ctx.UserId(), ctx.User, [def]))[def.Code];
        if (!acc.CanView) throw new ErpException("Không có quyền xem báo cáo nguồn này.", 403);
        var layout = CustomReportRules.Validate(source, input.Name, input.Definition ?? new(null, null, false, true, false, null, true, null, null, null, null, null, null));
        // Kiểm tham số như khi chạy (nhóm, sắp xếp, so sánh, lọc) bằng kỳ bất kỳ — báo cáo đã dựng gồm cả cột tự tính.
        var built = CustomReportRules.Build(source, id ?? 0, input.Name!.Trim(), input.Description, layout);
        var args = CustomReportRules.Args(layout);
        args["from"] = "2000-01-01"; args["to"] = "2000-12-31";
        ReportEngineEndpoints.ValidateArgs(built, k => args.GetValueOrDefault(k));
        if (input.RoleIds is { Length: > 0 } roles)
        {
            var known = await conn.ExecuteScalarAsync<int>("select count(*)::int from roles where id = any(@roles)", new { roles = roles.Distinct().ToArray() });
            if (known != roles.Distinct().Count()) throw new ErpException("Có vai trò không tồn tại.");
        }
        if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from custom_reports where company_id = @companyId and lower(name) = lower(@name) and id <> coalesce(@id, 0))",
                new { companyId = ctx.CompanyId(), name = input.Name.Trim(), id }))
            throw new ErpException("Đã có báo cáo tự thiết kế cùng tên.");
        return (source, layout);
    }
}
