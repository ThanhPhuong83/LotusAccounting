using System.Data;
using System.Text.Json;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Dashboard BI (204): danh sách / lập / sửa / xoá (report.design), xem số liệu (GET /bi-dashboards/{id}/data) — mỗi ô chạy báo cáo của nó bằng động cơ báo cáo
/// với kỳ tương đối; ô thuộc báo cáo người xem không được xem trả "denied" (không lộ số), các ô khác vẫn hiện.
/// </summary>
public static class BiDashboardEndpoints
{
    private static readonly JsonSerializerOptions Json = CustomReportRules.Json;

    public sealed class Row
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public string? Description { get; set; }
        public string Widgets { get; set; } = "[]";
        public int[]? RoleIds { get; set; }
        public bool Active { get; set; }
        public int? CreatedBy { get; set; }
        public string? CreatedByName { get; set; }
        public DateTime UpdatedAt { get; set; }
    }

    public sealed record Input(string? Name, string? Description, BiWidget[]? Widgets, int[]? RoleIds, bool Active = true);

    private const string Select = """
        select d.id as Id, d.name as Name, d.description as Description, d.widgets::text as Widgets, d.role_ids as RoleIds, d.active as Active,
               d.created_by as CreatedBy, u.full_name as CreatedByName, d.updated_at as UpdatedAt
        from bi_dashboards d left join users u on u.id = d.created_by
        """;

    private static BiWidget[] Widgets(Row r) => JsonSerializer.Deserialize<BiWidget[]>(r.Widgets, Json) ?? [];

    private static bool CanSee(HttpContext ctx, Row r, int? roleId)
        => ctx.User.IsAdmin() || r.CreatedBy == ctx.UserId() || ((r.Active || ctx.User.HasPerm(Perm.ReportDesign)) && (r.RoleIds is null || roleId is { } x && r.RoleIds.Contains(x)));

    private static Task<int?> RoleAsync(IDbConnection conn, HttpContext ctx)
        => conn.ExecuteScalarAsync<int?>("select role_id from users where id = @id", new { id = ctx.UserId() });

    private static async Task<Row> LoadAsync(IDbConnection conn, HttpContext ctx, int id)
    {
        var row = await conn.QuerySingleOrDefaultAsync<Row>(Select + " where d.company_id = @companyId and d.id = @id", new { companyId = ctx.CompanyId(), id })
            ?? throw new ErpException("Không có dashboard này.", 404);
        if (!CanSee(ctx, row, await RoleAsync(conn, ctx))) throw new ErpException(row.Active ? "Dashboard này chỉ dành cho vai trò được chọn." : "Dashboard đã tắt.", 403);
        return row;
    }

    /// <summary>Báo cáo của ô: báo cáo phân tích (xét quyền xem theo Trung tâm báo cáo) hoặc báo cáo tự thiết kế (xét như khi mở). Không xem được → ErpException 403.</summary>
    private static async Task<EngineReport> ReportAsync(IDbConnection conn, HttpContext ctx, string? code, Dictionary<string, EngineReport> cache)
    {
        code = code?.Trim() ?? "";
        if (cache.TryGetValue(code, out var hit)) return hit;
        EngineReport r;
        if (CustomReportRules.IdOf(code) is { } id)
            r = (await CustomReportEndpoints.LoadAsync(conn, ctx, id)).Report;
        else
        {
            r = ReportEngineSources.Find(code) ?? throw new ErpException($"Không có báo cáo \"{code}\".", 404);
            var def = ReportCatalog.Find(r.Code)!;
            var acc = (await ReportGate.AccessAsync(conn, ctx.CompanyId(), ctx.UserId(), ctx.User, [def]))[def.Code];
            if (!acc.CanView) throw new ErpException(acc.Reason ?? "Không có quyền xem báo cáo này.", 403);
        }
        return cache[code] = r;
    }

    private static decimal? Num(object? v) => v switch { null => null, decimal d => d, IConvertible c => Convert.ToDecimal(c), _ => null };

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/bi-dashboards").RequireAuthorization().CompanyScope().RequirePerm(Perm.ReportView);

        g.MapGet("/", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var roleId = await RoleAsync(conn, ctx);
            var rows = (await conn.QueryAsync<Row>(Select + " where d.company_id = @companyId order by d.name", new { companyId = ctx.CompanyId() }))
                .Where(r => CanSee(ctx, r, roleId));
            return Results.Ok(new
            {
                items = rows.Select(r => new
                {
                    r.Id, r.Name, r.Description, role_ids = r.RoleIds, r.Active, created_by_name = r.CreatedByName, updated_at = r.UpdatedAt, widgets = Widgets(r).Length,
                }),
                can_design = ctx.User.HasPerm(Perm.ReportDesign),
            });
        });

        // Báo cáo dùng được cho ô: báo cáo phân tích + báo cáo tự thiết kế người thiết kế xem được.
        g.MapGet("/reports", async (HttpContext ctx, Db db) =>
        {
            var defs = ReportEngineSources.All.Select(r => ReportCatalog.Find(r.Code)).OfType<ReportDef>().Where(d => ctx.User.HasPerm(d.Perm)).ToList();
            await using var conn = await db.OpenAsync();
            var acc = await ReportGate.AccessAsync(conn, ctx.CompanyId(), ctx.UserId(), ctx.User, defs);
            var list = ReportEngineSources.All.Where(r => acc.TryGetValue(r.Code, out var a) && a.CanView).Select(ReportEngineEndpoints.Describe).ToList();
            var ids = await conn.QueryAsync<int>("select id from custom_reports where company_id = @companyId and active order by name", new { companyId = ctx.CompanyId() });
            foreach (var id in ids)
            {
                try { list.Add(ReportEngineEndpoints.Describe((await CustomReportEndpoints.LoadAsync(conn, ctx, id)).Report)); }
                catch (ErpException) { /* không xem được báo cáo tự thiết kế này */ }
            }
            var roles = await conn.QueryAsync("select id, name from roles order by name");
            return Results.Ok(new
            {
                reports = list, roles, periods = BiRules.Periods.Select(p => new { code = p.Code, label = p.Label }), max_widgets = BiRules.MaxWidgets, max_top = BiRules.MaxTop,
            });
        }).RequirePerm(Perm.ReportDesign);

        g.MapGet("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var r = await LoadAsync(conn, ctx, id);
            return Results.Ok(new { r.Id, r.Name, r.Description, widgets = Widgets(r), role_ids = r.RoleIds, r.Active, created_by_name = r.CreatedByName, updated_at = r.UpdatedAt });
        });

        // Số liệu các ô. as_of (yyyy-MM-dd, mặc định hôm nay theo giờ Việt Nam) — mốc tính kỳ tương đối.
        g.MapGet("/{id:int}/data", async (HttpContext ctx, Db db, int id, DateTime? as_of) =>
        {
            Row row;
            await using (var c0 = await db.OpenAsync()) row = await LoadAsync(c0, ctx, id);
            var today = (as_of ?? TodoDigest.VnNow(DateTime.UtcNow)).Date;
            var cache = new Dictionary<string, EngineReport>();
            var result = new List<object>();
            var widgets = Widgets(row);
            for (var i = 0; i < widgets.Length; i++)
            {
                var w = widgets[i];
                try
                {
                    EngineReport r;
                    await using (var conn = await db.OpenAsync()) r = await ReportAsync(conn, ctx, w.Report, cache);
                    var m = r.Measures.FirstOrDefault(x => x.Code == w.Measure) ?? throw new ErpException($"Báo cáo không còn chỉ tiêu \"{w.Measure}\".");
                    var (from, to) = BiRules.Range(w.Period ?? "", today);
                    var args = Args(w, r, from, to);
                    var x = await ReportEngineEndpoints.ExecuteAsync(ctx.CompanyId(), db, r, k => args.GetValueOrDefault(k), ReportEngineRules.MaxRows);
                    var value = Num(x.Rows.FirstOrDefault(y => y.Kind == "total")?.Cells.GetValueOrDefault(m.Code));
                    object? cmp = null;
                    if (w.Kind == "kpi" && w.Compare is { } mode)
                    {
                        var (cf, ct) = EngineCompare.Period(mode, from, to);
                        var ca = Args(w, r, cf, ct);
                        var cx = await ReportEngineEndpoints.ExecuteAsync(ctx.CompanyId(), db, r, k => ca.GetValueOrDefault(k), ReportEngineRules.MaxRows);
                        var cv = Num(cx.Rows.FirstOrDefault(y => y.Kind == "total")?.Cells.GetValueOrDefault(m.Code));
                        cmp = new
                        {
                            label = mode == "prev" ? "Kỳ trước" : "Cùng kỳ năm trước", from = cf, to = ct, value = cv,
                            diff = value - cv, pct = cv is { } b && b != 0 && value is { } a ? Math.Round((a - b) / Math.Abs(b) * 100, 2) : (decimal?)null,
                        };
                    }
                    var points = w.Kind == "kpi" ? null : x.Rows.Where(y => y.Kind is "row" or "other")
                        .Select(y => new BiPoint(y.Label, Num(y.Cells.GetValueOrDefault(m.Code)), y.Kind == "other")).ToList();
                    // Đường theo tháng: đủ mọi tháng trong kỳ (tháng không phát sinh = 0), theo thứ tự thời gian.
                    if (w.Kind == "line" && points is not null) points = BiRules.FillMonths(points, from, to);
                    result.Add(new
                    {
                        index = i, title = w.Title ?? $"{m.Label} — {r.Title}", w.Kind, report = r.Code, report_title = r.Title,
                        measure = new { m.Code, m.Label, type = m.Type.ToString().ToLowerInvariant() },
                        group = r.Dims.FirstOrDefault(d => d.Code == w.Group)?.Label, period = BiRules.PeriodLabel(w.Period ?? ""), from, to, w.Width,
                        value, compare = cmp, points, truncated = x.Truncated,
                    });
                }
                catch (ErpException e)
                {
                    result.Add(new { index = i, title = w.Title ?? "(Ô không xem được)", w.Kind, w.Width, denied = e.Status == 403, error = e.Message });
                }
            }
            return Results.Ok(new { id = row.Id, name = row.Name, description = row.Description, as_of = today, widgets = result });
        });

        g.MapPost("/", async (HttpContext ctx, Db db, Input input) =>
        {
            await using var conn = await db.OpenAsync();
            var widgets = await ValidateAsync(conn, ctx, input, null);
            var id = await conn.ExecuteScalarAsync<int>("""
                insert into bi_dashboards(company_id, name, description, widgets, role_ids, active, created_by)
                values (@companyId, @name, @description, @widgets::jsonb, @roleIds, @active, @userId) returning id
                """, new
            {
                companyId = ctx.CompanyId(), name = input.Name!.Trim(), description = Desc(input.Description), widgets = JsonSerializer.Serialize(widgets, Json),
                roleIds = Roles(input.RoleIds), active = input.Active, userId = ctx.UserId(),
            });
            return Results.Ok(new { id });
        }).RequirePerm(Perm.ReportDesign);

        g.MapPut("/{id:int}", async (HttpContext ctx, Db db, int id, Input input) =>
        {
            await using var conn = await db.OpenAsync();
            await LoadAsync(conn, ctx, id);
            var widgets = await ValidateAsync(conn, ctx, input, id);
            await conn.ExecuteAsync("""
                update bi_dashboards set name = @name, description = @description, widgets = @widgets::jsonb, role_ids = @roleIds, active = @active, updated_at = now()
                where id = @id and company_id = @companyId
                """, new
            {
                id, companyId = ctx.CompanyId(), name = input.Name!.Trim(), description = Desc(input.Description), widgets = JsonSerializer.Serialize(widgets, Json),
                roleIds = Roles(input.RoleIds), active = input.Active,
            });
            return Results.Ok(new { id });
        }).RequirePerm(Perm.ReportDesign);

        g.MapDelete("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            await LoadAsync(conn, ctx, id);
            await conn.ExecuteAsync("delete from bi_dashboards where id = @id and company_id = @companyId", new { id, companyId = ctx.CompanyId() });
            return Results.Ok(new { id });
        }).RequirePerm(Perm.ReportDesign);
    }

    /// <summary>Ô chỉ số: cộng nhóm theo tháng (hoặc chiều đầu) để CSDL gom trước — không liệt kê từng dòng chứng từ; giá trị lấy ở dòng TỔNG CỘNG.</summary>
    private static Dictionary<string, string?> Args(BiWidget w, EngineReport r, DateTime from, DateTime to)
    {
        var a = BiRules.Args(w, from, to);
        if (w.Kind == "kpi") a["group1"] = (r.Dims.FirstOrDefault(d => d.Time) ?? r.Dims[0]).Code;
        return a;
    }

    private static string? Desc(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim().Length > 500 ? s.Trim()[..500] : s.Trim();
    private static int[]? Roles(int[]? ids) => ids is { Length: > 0 } ? ids.Distinct().Order().ToArray() : null;

    private static async Task<BiWidget[]> ValidateAsync(IDbConnection conn, HttpContext ctx, Input input, int? id)
    {
        var name = (input.Name ?? "").Trim();
        if (name.Length == 0) throw new ErpException("Nhập tên dashboard.");
        if (name.Length > 150) throw new ErpException("Tên dashboard tối đa 150 ký tự.");
        var ws = input.Widgets ?? [];
        if (ws.Length == 0) throw new ErpException("Thêm ít nhất một ô.");
        if (ws.Length > BiRules.MaxWidgets) throw new ErpException($"Tối đa {BiRules.MaxWidgets} ô.");
        var cache = new Dictionary<string, EngineReport>();
        var list = new List<BiWidget>();
        for (var i = 0; i < ws.Length; i++)
        {
            EngineReport r;
            try { r = await ReportAsync(conn, ctx, ws[i].Report, cache); }
            catch (ErpException e) { throw new ErpException($"Ô {i + 1}: {e.Message}", e.Status == 404 ? 400 : e.Status); }
            var w = BiRules.Validate(ws[i] with { Report = r.Code }, r, i);
            var args = Args(w, r, DateTime.Today.AddMonths(-1), DateTime.Today);
            try { ReportEngineEndpoints.ValidateArgs(r, k => args.GetValueOrDefault(k)); }
            catch (ErpException e) { throw new ErpException($"Ô {i + 1}: {e.Message}"); }
            list.Add(w);
        }
        if (input.RoleIds is { Length: > 0 } roles
            && await conn.ExecuteScalarAsync<int>("select count(*)::int from roles where id = any(@roles)", new { roles = roles.Distinct().ToArray() }) != roles.Distinct().Count())
            throw new ErpException("Có vai trò không tồn tại.");
        if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from bi_dashboards where company_id = @companyId and lower(name) = lower(@name) and id <> coalesce(@id, 0))",
                new { companyId = ctx.CompanyId(), name, id }))
            throw new ErpException("Đã có dashboard cùng tên.");
        return [.. list];
    }
}
