using System.Text;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Động cơ báo cáo chung (196): GET /report-engine/defs (khai báo các báo cáo người dùng được xem) và mỗi báo cáo một đường dẫn riêng
/// GET /report-engine/&lt;mã&gt;/run — để cổng báo cáo (195) chặn đúng theo cấu hình từng báo cáo. Cộng nhóm làm ở CSDL (GROUP BY theo biểu thức chiều đã khai)
/// rồi ReportEngineRules dựng dòng nhóm / tổng cộng; nguồn tính bằng C# (TSCĐ) gom bằng ReportEngineRules.Aggregate.
/// </summary>
public static class ReportEngineEndpoints
{
    private static string Lit(string s) => "'" + s.Replace("'", "''") + "'";

    public static object Describe(EngineReport r) => new
    {
        r.Code, r.Title, r.Description, r.Note, draft_option = r.DraftOption, default_group1 = r.DefaultGroup1, default_group2 = r.DefaultGroup2,
        dims = r.Dims.Select(d => new { d.Code, d.Label, d.Time }),
        measures = r.Measures.Select(m => new { m.Code, m.Label, type = m.Type.ToString().ToLowerInvariant() }),
        detail = r.Detail.Select(c => new { c.Code, c.Label, type = c.Type.ToString().ToLowerInvariant() }),
        filters = r.Filters.Select(f => new { f.Code, f.Label, f.Kind, f.Default, f.Required, options = f.Options?.Select(o => new { value = o.Value, label = o.Label }) }),
    };

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/report-engine").RequireAuthorization().CompanyScope().RequirePerm(Perm.ReportView);

        g.MapGet("/defs", async (HttpContext ctx, Db db) =>
        {
            var defs = ReportEngineSources.All.Select(r => ReportCatalog.Find(r.Code)).OfType<ReportDef>().Where(d => ctx.User.HasPerm(d.Perm)).ToList();
            await using var conn = await db.OpenAsync();
            var acc = await ReportGate.AccessAsync(conn, ctx.CompanyId(), ctx.UserId(), ctx.User, defs);
            return Results.Ok(ReportEngineSources.All.Where(r => acc.TryGetValue(r.Code, out var a) && a.CanView)
                .Select(r => new { def = Describe(r), can_export = acc[r.Code].CanExport }));
        });

        foreach (var report in ReportEngineSources.All)
        {
            var r = report;
            g.MapGet($"/{r.Code}/run", async (HttpContext ctx, Db db, DateTime from, DateTime to, string? group1, string? group2, bool? detail, bool? total,
                bool? draft, string? sort, bool? desc, int? top, string? compare, string? cmp_measure) =>
            {
                var q = new EngineRequest(from.Date, to.Date, group1, group2, detail ?? false, total ?? true, draft ?? false,
                    r.Filters.ToDictionary(f => f.Code, f => (string?)ctx.Request.Query["f_" + f.Code].FirstOrDefault()),
                    string.IsNullOrWhiteSpace(sort) ? null : sort, desc ?? true, top,
                    string.IsNullOrWhiteSpace(compare) ? null : compare, string.IsNullOrWhiteSpace(cmp_measure) ? null : cmp_measure);
                var (g1, g2, det) = ReportEngineRules.Validate(r, q);
                var fv = ReportEngineRules.FilterValues(r, q);
                var order = ReportEngineRules.Order(r, q);
                var cmp = ReportEngineRules.Compare(r, q);
                await using var conn = await db.OpenAsync();
                async Task<(List<EngineLeaf>, bool)> Load(DateTime from, DateTime to) => r.Loader is null
                    ? await RunSql(conn, r, ctx.CompanyId(), q with { From = from, To = to }, fv, g1, g2, det)
                    : RunLoaded(r, await r.Loader(new(conn, ctx.CompanyId(), from, to, q.Draft, fv)), g1, g2, det);
                var (leaves, truncated) = await Load(q.From, q.To);
                if (cmp is not null)
                {
                    var (prev, t2) = await Load(cmp.From, cmp.To);
                    leaves = ReportEngineRules.Merge(leaves, prev);
                    truncated |= t2;
                }
                var rows = ReportEngineRules.Build(r, leaves, g1 is not null, g2 is not null, det, q.Total, order, cmp);
                return Results.Ok(new
                {
                    r.Code, r.Title, from = q.From, to = q.To, group1 = g1?.Label, group2 = g2?.Label, detail = det, truncated,
                    sort = order.Sort?.Label, desc = order.Desc, top = order.Top,
                    compare = cmp is null ? null : new
                    {
                        mode = cmp.Mode, label = cmp.PeriodLabel, from = cmp.From, to = cmp.To, measure = cmp.Measure.Code,
                        columns = ReportEngineRules.CompareColumns(r, q).Select(m => new { m.Code, m.Label, type = m.Type.ToString().ToLowerInvariant() }),
                    },
                    max_rows = ReportEngineRules.MaxRows, rows = rows.Select(x => new { x.Kind, x.Level, x.Label, x.Cells }),
                });
            });
        }
    }

    private static (List<EngineLeaf>, bool) RunLoaded(EngineReport r, List<Dictionary<string, object?>> data, EngineDim? g1, EngineDim? g2, bool detail)
    {
        var leaves = ReportEngineRules.Aggregate(r, data, g1, g2, detail);
        return leaves.Count > ReportEngineRules.MaxRows ? (leaves.Take(ReportEngineRules.MaxRows).ToList(), true) : (leaves, false);
    }

    /// <summary>Câu lệnh chạy: (nguồn) b + lọc → GROUP BY chiều (tổng hợp) hoặc từng dòng (chi tiết), sắp theo khoá nhóm, giới hạn MaxRows + 1.</summary>
    public static string BuildSql(EngineReport r, IReadOnlyDictionary<string, object?> fv, EngineDim? g1, EngineDim? g2, bool detail)
    {
        var where = new List<string>();
        foreach (var f in r.Filters)
        {
            if (fv.GetValueOrDefault(f.Code) is null) continue;
            where.Add(f.Kind == "account" ? $"b.{f.Column} like @f_{f.Code} || '%'" : $"b.{f.Column} = @f_{f.Code}");
        }
        var sums = r.Measures.Where(m => m.Sum is not null).ToList();
        var k1 = g1?.Key ?? "null::text";
        var k2 = g2?.Key ?? "null::text";
        string Label(EngineDim? d) => d is null ? "null::text" : detail ? $"coalesce({d.Text}, {Lit(d.Empty)})" : $"coalesce(max({d.Text}), {Lit(d.Empty)})";
        var sb = new StringBuilder("select ");
        sb.Append($"({k1})::text as k1, {Label(g1)} as l1, ({k2})::text as k2, {Label(g2)} as l2");
        foreach (var m in sums) sb.Append(detail ? $", coalesce({m.Sum}, 0)::numeric as m_{m.Code}" : $", coalesce(sum({m.Sum}), 0)::numeric as m_{m.Code}");
        if (detail) foreach (var c in r.Detail) sb.Append($", {c.Expr} as c_{c.Code}");
        sb.Append("\nfrom (\n").Append(r.Sql).Append("\n) b");
        if (where.Count > 0) sb.Append("\nwhere ").Append(string.Join(" and ", where));
        if (!detail) sb.Append("\ngroup by 1, 3");
        sb.Append("\norder by 1 nulls last, 3 nulls last");
        if (detail && r.DetailOrder.Length > 0) sb.Append(", ").Append(r.DetailOrder);
        sb.Append($"\nlimit {ReportEngineRules.MaxRows + 1}");
        return sb.ToString();
    }

    private static async Task<(List<EngineLeaf>, bool)> RunSql(System.Data.IDbConnection conn, EngineReport r, int companyId, EngineRequest q,
        IReadOnlyDictionary<string, object?> fv, EngineDim? g1, EngineDim? g2, bool detail)
    {
        var p = new DynamicParameters(new { companyId, from = q.From, to = q.To, draft = q.Draft });
        foreach (var (k, v) in fv) p.Add("f_" + k, v);
        var data = (await conn.QueryAsync(BuildSql(r, fv, g1, g2, detail), p, commandTimeout: 120)).Cast<IDictionary<string, object?>>().ToList();
        var truncated = data.Count > ReportEngineRules.MaxRows;
        if (truncated) data.RemoveAt(data.Count - 1);
        var sums = r.Measures.Where(m => m.Sum is not null).ToList();
        var leaves = data.Select(d => new EngineLeaf(
            d["k1"] as string, d["l1"] as string, d["k2"] as string, d["l2"] as string,
            sums.ToDictionary(m => m.Code, m => d["m_" + m.Code] is { } v ? Convert.ToDecimal(v) : 0m),
            detail ? r.Detail.ToDictionary(c => c.Code, c => d["c_" + c.Code]) : null)).ToList();
        return (leaves, truncated);
    }
}
