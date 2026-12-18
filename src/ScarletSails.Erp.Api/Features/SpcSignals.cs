using System.Data;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <param name="CauseGroup">Nhóm nguyên nhân 6M: man, machine, material, method, measurement, environment.</param>
/// <param name="Close">true = đóng (phải đủ nhóm nguyên nhân, nguyên nhân, hành động); false = để mở / mở lại.</param>
public sealed record SpcSignalInput(string? CauseGroup, string? Cause, string? Action, int? NcrId, bool Close);

/// <summary>
/// Điểm bất thường trên biểu đồ kiểm soát (284). Lúc ghi kết quả phiếu kiểm, mỗi chỉ tiêu định lượng (và tỷ lệ không phù hợp của lô kiểm theo AQL, số khuyết tật c / u — 294)
/// thuộc một bộ giới hạn đã chốt được xét theo phép kiểm của bộ đó; vi phạm thì lập / cập nhật điểm bất thường, hết vi phạm thì xoá.
/// Chưa chốt giới hạn thì không xét (giới hạn thử còn đổi theo dữ liệu).
/// Tỷ lệ hỏng công đoạn (295): điểm của một ngày ở trung tâm công việc, xét lại mỗi khi số đạt / hỏng / cần làm lại của ngày đó đổi.
/// </summary>
public static class SpcSignals
{
    public static readonly string[] CauseGroups = ["man", "machine", "material", "method", "measurement", "environment"];

    public static string? CauseGroupName(string? g) => g switch
    {
        "man" => "Con người",
        "machine" => "Máy móc, thiết bị",
        "material" => "Nguyên vật liệu",
        "method" => "Phương pháp",
        "measurement" => "Đo lường",
        "environment" => "Môi trường",
        _ => null,
    };

    /// <summary>Xét phiếu kiểm vừa ghi kết quả (doc = inspection / check); trả các điểm bất thường hiện có của phiếu để báo người kiểm.</summary>
    public static async Task<List<object>> EvaluateAsync(IDbConnection conn, IDbTransaction tx, int companyId, string doc, int docId)
    {
        var insp = doc == "inspection";
        var (table, results, key, dateSql) = doc switch
        {
            "inspection" => ("qc_inspections", "qc_inspection_results", "inspection_id", "coalesce(inspected_date, receipt_date)"),
            "check" => ("qc_checks", "qc_check_results", "check_id", "coalesce(inspected_date, check_date)"),
            _ => ("qc_station_samples", "qc_station_sample_results", "sample_id", "sample_date"),
        };
        var d = await conn.QuerySingleAsync<(int? PlanId, int ItemId, DateTime Date)>($"select plan_id, item_id, {dateSql}::timestamp from {table} where id = @docId", new { docId }, tx);
        var found = new List<object>();
        if (d.PlanId is not int planId)
        {
            await conn.ExecuteAsync($"delete from qc_spc_signals where {key} = @docId", new { docId }, tx);
            return found;
        }
        // Chỉ tiêu định lượng của phiếu, và các biểu đồ thuộc tính của lô: p (đơn vị không phù hợp), c / u (số khuyết tật, 294).
        var criteria = (await conn.QueryAsync<string>($"select name from {results} where {key} = @docId and kind = 'measure'", new { docId }, tx))
            .Select(n => (Crit: n, Chart: (string?)null)).ToList();
        if (doc != "sample") criteria.AddRange(new[] { "p", "c", "u" }.Select(x => (Crit: "", Chart: (string?)x)));
        var pointKey = doc switch { "inspection" => "I", "check" => "C", _ => "S" } + docId;
        foreach (var (crit, chart) in criteria)
        {
            var attr = chart ?? "";
            if (chart is not null && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from qc_spc_limits where plan_id = @planId and criterion = '' and chart = @chart)", new { planId, chart }, tx))
            {
                await conn.ExecuteAsync($"delete from qc_spc_signals where {key} = @docId and criterion = '' and chart = @chart", new { docId, chart }, tx);
                continue;
            }
            var scope = await SpcEndpoints.ScopeItemAsync(conn, tx, planId, crit, d.ItemId, chart);
            var (points, _) = await SpcEndpoints.ChartAsync(conn, tx, companyId, planId, crit, scope, d.Date, chart);
            var pt = points.FirstOrDefault(x => (string)x["key"]! == pointKey);
            var tests = pt?["tests"] as List<int> ?? [];
            var dispOut = pt?["disp_out"] is true;
            if (pt is null || pt["limit_id"] is null || (tests.Count == 0 && !dispOut))
            {
                await conn.ExecuteAsync($"delete from qc_spc_signals where {key} = @docId and criterion = @crit and coalesce(chart, '') = @attr", new { docId, crit, attr }, tx);
                continue;
            }
            var args = new { companyId, planId, crit, chart, attr, itemId = d.ItemId, docId, date = d.Date, value = (double)pt["x"]!, tests = tests.Select(t => (short)t).ToArray(), dispOut, limitId = (int)pt["limit_id"]! };
            var id = await conn.ExecuteScalarAsync<int?>($"""
                update qc_spc_signals set subgroup_date = @date::date, value = @value, tests = @tests, disp_out = @dispOut, limit_id = @limitId, item_id = @itemId
                where {key} = @docId and criterion = @crit and coalesce(chart, '') = @attr returning id
                """, args, tx)
                ?? await conn.ExecuteScalarAsync<int>($"""
                insert into qc_spc_signals(company_id, plan_id, criterion, chart, item_id, {key}, subgroup_date, value, tests, disp_out, limit_id)
                values (@companyId, @planId, @crit, @chart, @itemId, @docId, @date::date, @value, @tests, @dispOut, @limitId) returning id
                """, args, tx);
            var what = chart switch { "p" => "Tỷ lệ không phù hợp của lô", "c" => "Số khuyết tật của lô", "u" => "Số khuyết tật trên một đơn vị", _ => crit };
            found.Add(new
            {
                id, criterion = crit, chart, tests, disp_out = dispOut,
                message = $"{what}: " + string.Join("; ", tests.Select(Spc.TestName).Concat(dispOut ? ["độ phân tán ngoài giới hạn kiểm soát"] : [])),
            });
        }
        return found;
    }

    /// <summary>
    /// Xét ngày báo cáo của công đoạn ở trung tâm (295): bộ giới hạn của cả trung tâm và, nếu có, bộ riêng của sản phẩm; vi phạm thì lập / cập nhật điểm bất thường
    /// của ngày, hết vi phạm thì xoá. Gọi sau mọi thay đổi số đạt, hỏng, cần làm lại (lưu / xoá báo cáo, kết luận / huỷ kết luận kiểm công đoạn).
    /// </summary>
    public static async Task<List<object>> EvaluateDayAsync(IDbConnection conn, IDbTransaction tx, int companyId, int operationId, DateTime date)
    {
        var found = new List<object>();
        var op = await conn.QuerySingleOrDefaultAsync<(int WorkCenterId, string WcCode, int ItemId, string ItemCode)>("""
            select p.work_center_id, w.code, l.item_id, i.code from production_order_operations p join work_centers w on w.id = p.work_center_id
                join production_order_lines l on l.id = p.line_id join items i on i.id = l.item_id
            where p.id = @operationId and w.company_id = @companyId
            """, new { operationId, companyId }, tx);
        if (op.WcCode is null) return found;
        var key = Spc.DayKey(date);
        foreach (var scope in new int?[] { null, op.ItemId })
        {
            var args = new { companyId, wc = op.WorkCenterId, scope, date = date.Date };
            List<Dictionary<string, object?>> points = [];
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from qc_spc_limits where work_center_id = @wc and coalesce(item_id, 0) = coalesce(@scope, 0))", args, tx))
                (points, _) = await SpcEndpoints.WcChartAsync(conn, tx, companyId, op.WorkCenterId, scope, date.Date);
            var pt = points.FirstOrDefault(x => (string)x["key"]! == key);
            var tests = pt?["tests"] as List<int> ?? [];
            if (pt is null || pt["limit_id"] is null || tests.Count == 0)
            {
                await conn.ExecuteAsync("delete from qc_spc_signals where work_center_id = @wc and coalesce(item_id, 0) = coalesce(@scope, 0) and subgroup_date = @date::date", args, tx);
                continue;
            }
            var id = await conn.ExecuteScalarAsync<int>("""
                insert into qc_spc_signals(company_id, work_center_id, criterion, chart, item_id, subgroup_date, value, tests, disp_out, limit_id)
                values (@companyId, @wc, '', 'p', @scope, @date::date, @value, @tests, false, @limitId)
                on conflict (work_center_id, (coalesce(item_id, 0)), subgroup_date) where work_center_id is not null
                do update set value = excluded.value, tests = excluded.tests, limit_id = excluded.limit_id
                returning id
                """, new { args.companyId, args.wc, args.scope, args.date, value = (double)pt["x"]!, tests = tests.Select(t => (short)t).ToArray(), limitId = (int)pt["limit_id"]! }, tx);
            found.Add(new
            {
                id, criterion = "", chart = "p", work_center_id = op.WorkCenterId, item_id = scope, tests, disp_out = false,
                message = $"Tỷ lệ hỏng ngày {date:dd'/'MM'/'yyyy} ở trung tâm {op.WcCode}{(scope is null ? "" : $" (sản phẩm {op.ItemCode})")}: " + string.Join("; ", tests.Select(Spc.TestName)),
            });
        }
        return found;
    }

    // Phiếu không phù hợp gắn được với điểm bất thường s: lập từ chính phiếu kiểm; đo tại trạm — cùng lệnh; tỷ lệ hỏng công đoạn — từ công đoạn ở trung tâm có báo cáo ngày đó.
    private const string NcrLink = """
        (n.qc_inspection_id = s.inspection_id or n.qc_check_id = s.check_id
         or n.production_order_id = (select sm.order_id from qc_station_samples sm where sm.id = s.sample_id)
         or (s.work_center_id is not null and n.operation_id in (select r.operation_id from production_operation_reports r join production_order_operations p on p.id = r.operation_id
                                                                 where p.work_center_id = s.work_center_id and r.report_date = s.subgroup_date)))
        """;

    public static void Map(RouteGroupBuilder g)
    {
        g.MapGet("/spc/signals", async (HttpContext ctx, Db db, string? status, int? planId, int? workCenterId) =>
        {
            await using var conn = await db.OpenAsync();
            // Tỷ lệ hỏng công đoạn (295): nguồn là trung tâm (plan_code = mã trung tâm), phiếu là ngày; report_id = báo cáo nhiều hàng không phù hợp nhất của ngày (để lập phiếu không phù hợp).
            var rows = await conn.QueryAsync("""
                select s.id, s.plan_id, s.work_center_id, coalesce(p.code, w.code) as plan_code, coalesce(p.name, w.name) as plan_name, s.criterion, s.item_id, i.code as item_code, i.name as item_name,
                       case when s.inspection_id is not null then 'inspection' when s.check_id is not null then 'check' when s.sample_id is not null then 'sample' else 'day' end as doc,
                       coalesce(s.inspection_id, s.check_id, s.sample_id, 0) as doc_id,
                       coalesce(q.insp_no, c.check_no, sm.sample_no, to_char(s.subgroup_date, 'DD/MM/YYYY')) as doc_no, s.subgroup_date, s.value, s.tests, s.disp_out, s.status, s.cause_group, s.cause, s.action,
                       s.ncr_id, n.ncr_no, s.detected_at, s.closed_at, cu.full_name as closed_by_name, coalesce(s.chart, l.chart) as chart,
                       case when s.work_center_id is not null then (
                           select r.id from production_operation_reports r join production_order_operations op on op.id = r.operation_id join production_order_lines ol on ol.id = op.line_id
                           where op.work_center_id = s.work_center_id and r.report_date = s.subgroup_date and r.rework_for_id is null and (s.item_id is null or ol.item_id = s.item_id)
                           order by r.scrap_qty + r.rework_qty desc, r.id limit 1) end as report_id
                from qc_spc_signals s left join qc_plans p on p.id = s.plan_id left join work_centers w on w.id = s.work_center_id left join items i on i.id = s.item_id
                     left join qc_inspections q on q.id = s.inspection_id left join qc_checks c on c.id = s.check_id left join qc_station_samples sm on sm.id = s.sample_id left join ncrs n on n.id = s.ncr_id
                     left join users cu on cu.id = s.closed_by left join qc_spc_limits l on l.id = s.limit_id
                where s.company_id = @companyId and (@status::varchar is null or s.status = @status) and (@planId::int is null or s.plan_id = @planId)
                  and (@workCenterId::int is null or s.work_center_id = @workCenterId)
                order by s.status desc, s.subgroup_date desc, s.id desc
                limit 500
                """, new { companyId = ctx.CompanyId(), status = status is "open" or "closed" ? status : null, planId, workCenterId });
            return Results.Ok(new
            {
                rows = rows.Select(r => new
                {
                    r.id, r.plan_id, r.work_center_id, r.report_id, r.plan_code, r.plan_name, r.criterion, r.item_id, r.item_code, r.item_name, r.doc, r.doc_id, r.doc_no, r.subgroup_date, r.value,
                    tests = (short[])r.tests, test_names = ((short[])r.tests).Select(t => Spc.TestName(t)), r.disp_out, r.status, r.cause_group, cause_group_name = CauseGroupName(r.cause_group),
                    r.cause, r.action, r.ncr_id, r.ncr_no, r.detected_at, r.closed_at, r.closed_by_name, r.chart,
                }),
                cause_groups = CauseGroups.Select(x => new { code = x, name = CauseGroupName(x) }),
            });
        }).RequirePerm(Perm.VoucherView);

        // Phiếu không phù hợp gắn được: phiếu lập từ chính phiếu kiểm đó (tỷ lệ hỏng công đoạn: từ công đoạn ở trung tâm có báo cáo ngày đó).
        g.MapGet("/spc/signals/{id:int}/ncrs", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync($"""
                select n.id, n.ncr_no, n.title, n.status from qc_spc_signals s join ncrs n on n.company_id = s.company_id and {NcrLink}
                where s.id = @id and s.company_id = @companyId and n.status <> 'cancelled' order by n.id desc
                """, new { id, companyId = ctx.CompanyId() }));
        }).RequirePerm(Perm.VoucherView);

        g.MapPut("/spc/signals/{id:int}", async (HttpContext ctx, Db db, int id, SpcSignalInput i) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
            var (group, cause, action) = (Clean(i.CauseGroup), Clean(i.Cause), Clean(i.Action));
            if (group is not null && !CauseGroups.Contains(group)) throw new ErpException("Nhóm nguyên nhân: con người, máy móc, nguyên vật liệu, phương pháp, đo lường hoặc môi trường.");
            if (cause is { Length: > 1000 } || action is { Length: > 1000 }) throw new ErpException("Nguyên nhân, hành động khắc phục tối đa 1.000 ký tự.");
            if (i.Close && (group is null || cause is null || action is null)) throw new ErpException("Đóng điểm bất thường phải ghi nhóm nguyên nhân, nguyên nhân và hành động khắc phục.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var wc = (await conn.QueryAsync<bool>("select work_center_id is not null from qc_spc_signals where id = @id and company_id = @companyId for update", new { id, companyId }, tx))
                .Cast<bool?>().FirstOrDefault() ?? throw new ErpException("Không tìm thấy điểm bất thường.", 404);
            if (i.NcrId is int nid && !await conn.ExecuteScalarAsync<bool>($"""
                    select exists(select 1 from qc_spc_signals s join ncrs n on n.company_id = s.company_id and {NcrLink}
                                  where s.id = @id and n.id = @nid and n.status <> 'cancelled')
                    """, new { nid, id }, tx))
                throw new ErpException(wc ? "Phiếu không phù hợp phải lập từ một công đoạn ở trung tâm này có báo cáo ngày đó, và chưa huỷ."
                    : "Phiếu không phù hợp phải lập từ chính phiếu kiểm (đo tại trạm: cùng lệnh sản xuất) của điểm này và chưa huỷ.");
            await conn.ExecuteAsync("""
                update qc_spc_signals set cause_group = @group, cause = @cause, action = @action, ncr_id = @NcrId, updated_by = @userId, updated_at = now(),
                    status = case when @Close then 'closed' else 'open' end,
                    closed_by = case when @Close then coalesce(closed_by, @userId) end, closed_at = case when @Close then coalesce(closed_at, now()) end
                where id = @id
                """, new { group, cause, action, i.NcrId, userId, i.Close, id }, tx);
            await Audit.WriteAsync(conn, tx, companyId, userId, "update", "qc_spc_signals", id, i.Close ? $"Đóng điểm bất thường: {CauseGroupName(group)} — {cause}" : "Ghi nguyên nhân điểm bất thường");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.QcEdit);
    }
}
