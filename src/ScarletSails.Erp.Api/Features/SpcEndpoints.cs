using System.Data;
using System.Text.Json;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <param name="Criterion">Tên chỉ tiêu định lượng; để trống = biểu đồ thuộc tính (<paramref name="Chart"/>).</param>
/// <param name="Chart">Chỉ tiêu để trống: p (tỷ lệ đơn vị không phù hợp, mặc định), c (số khuyết tật), u (số khuyết tật trên một đơn vị) — 294.</param>
/// <param name="Excluded">Khoá nhóm con (I + số phiếu kiểm nhập kho, C + số phiếu kiểm công đoạn / giao hàng) không tính vào giới hạn — đã rõ nguyên nhân.</param>
public sealed record SpcFreezeInput(int PlanId, string? Criterion, int? ItemId, DateTime EffectiveFrom, DateTime DataFrom, DateTime DataTo, List<string>? Excluded,
    List<int>? Tests, string? Note, string? Chart = null);

/// <summary>
/// Biểu đồ kiểm soát (283). Nhóm con = một lần kiểm (phiếu kiểm nhập kho, phiếu kiểm công đoạn hoặc giao hàng) theo kế hoạch kiểm + chỉ tiêu,
/// xếp theo ngày kiểm. Giới hạn: bộ đã chốt có hiệu lực tại ngày của nhóm con; trước lần chốt đầu tiên là giới hạn thử tính từ chính các nhóm con đó.
/// </summary>
public static class SpcEndpoints
{
    // Lớp có thuộc tính (không dùng record vị trí): Dapper ánh xạ cột mảng numeric[] / smallint[] qua thuộc tính.
    private sealed class Sub
    {
        public string Key { get; init; } = ""; public int DocId { get; init; } public string Doc { get; init; } = ""; public string No { get; init; } = ""; public DateTime D { get; init; }
        public int ItemId { get; init; } public string ItemCode { get; init; } = ""; public string? PartnerCode { get; init; } public string Source { get; init; } = "";
        public string? OrderCode { get; init; } public string? WorkCenterCode { get; init; } public int N { get; init; } public decimal? Measured { get; init; }
        public decimal[]? Vals { get; init; } public decimal? SampleQty { get; init; } public int? Defectives { get; init; }
        public int? Nonconformities { get; init; } public decimal? InspectedUnits { get; init; } public string? DefectDetail { get; init; }
    }

    private sealed class LimitRow
    {
        public int Id { get; init; } public DateTime EffectiveFrom { get; init; } public double Center { get; init; } public double? Ucl { get; init; } public double? Lcl { get; init; }
        public double? DispCenter { get; init; } public double? DispUcl { get; init; } public double? DispLcl { get; init; } public double? Sigma { get; init; }
        public DateTime DataFrom { get; init; } public DateTime DataTo { get; init; } public int Subgroups { get; init; } public string Excluded { get; init; } = "[]";
        public short[] Tests { get; init; } = []; public string Note { get; init; } = ""; public string? CreatedByName { get; init; } public DateTime CreatedAt { get; init; }
    }

    private sealed record Ctx(int PlanId, string Criterion, string Chart, int N, decimal? Min, decimal? Max, string? Unit, int? ItemId);

    public static void Map(RouteGroupBuilder g)
    {
        g.MapGet("/spc/options", async (HttpContext ctx, Db db, int planId) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var plan = await conn.QuerySingleOrDefaultAsync("select id, item_id, aql, count_defects, defect_unit from qc_plans where id = @planId and company_id = @companyId", new { planId, companyId })
                ?? throw new ErpException("Không tìm thấy kế hoạch kiểm.", 404);
            var criteria = (await conn.QueryAsync("""
                select name, unit, min_value, max_value, subgroup_size from qc_plan_criteria where plan_id = @planId and kind = 'measure' order by seq
                """, new { planId })).Select(c => new { c.name, c.unit, c.min_value, c.max_value, c.subgroup_size, chart = Spc.ChartFor((int)c.subgroup_size), chart_name = Spc.ChartName(Spc.ChartFor((int)c.subgroup_size)) });
            var items = await conn.QueryAsync("""
                select i.id, i.code, i.name from items i
                where i.id in (select item_id from qc_inspections where plan_id = @planId union select item_id from qc_checks where plan_id = @planId
                               union select item_id from qc_station_samples where plan_id = @planId)
                order by i.code
                """, new { planId });
            var pData = await conn.ExecuteScalarAsync<bool>("""
                select exists(select 1 from qc_inspections where plan_id = @planId and defectives is not null and sample_qty > 0)
                    or exists(select 1 from qc_checks where plan_id = @planId and defectives is not null and sample_qty > 0)
                """, new { planId });
            var cData = await conn.ExecuteScalarAsync<bool>("""
                select exists(select 1 from qc_inspections where plan_id = @planId and nonconformities is not null)
                    or exists(select 1 from qc_checks where plan_id = @planId and nonconformities is not null)
                """, new { planId });
            return Results.Ok(new { criteria, items, p_available = plan.aql != null || pData, c_available = (bool)plan.count_defects || cData, defect_unit = (string?)plan.defect_unit,
                tests = Spc.AllTests.Select(t => new { test = t, name = Spc.TestName(t) }) });
        }).RequirePerm(Perm.VoucherView);

        g.MapGet("/spc", async (HttpContext ctx, Db db, int planId, string? criterion, int? itemId, DateTime? from, DateTime? to, int? partnerId, string? source,
            int? workCenterId, string? tests, string? chart) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var c = await ContextAsync(conn, null, companyId, planId, criterion, itemId, chart);
            var subs = await SubgroupsAsync(conn, null, companyId, c, from, to, partnerId, source, workCenterId);
            var sets = await LimitSetsAsync(conn, null, c);
            var testSet = ParseTests(tests) ?? sets.LastOrDefault()?.Tests.Select(t => (int)t).ToList() ?? [.. Spc.DefaultTests];
            var (body, points) = Build(c, subs, sets, testSet);
            // Điểm bất thường đã ghi nhận lúc ghi kết quả (284): tình trạng xử lý, nguyên nhân.
            var signals = (await conn.QueryAsync<(string Key, int Id, string Status, string? CauseGroup, string? Cause, string? Action, string? NcrNo)>("""
                select case when s.inspection_id is not null then 'I' || s.inspection_id when s.check_id is not null then 'C' || s.check_id else 'S' || s.sample_id end, s.id, s.status, s.cause_group, s.cause, s.action, n.ncr_no
                from qc_spc_signals s left join ncrs n on n.id = s.ncr_id where s.plan_id = @PlanId and s.criterion = @Criterion and coalesce(s.chart, '') = @attr
                """, new { c.PlanId, c.Criterion, attr = Spc.IsAttribute(c.Chart) ? c.Chart : "" })).ToDictionary(x => x.Key);
            foreach (var pt in points)
                if (signals.TryGetValue((string)pt["key"]!, out var sg))
                    pt["signal"] = new { id = sg.Id, status = sg.Status, cause_group = sg.CauseGroup, cause_group_name = SpcSignals.CauseGroupName(sg.CauseGroup), cause = sg.Cause, action = sg.Action, ncr_no = sg.NcrNo };
            return Results.Ok(body);
        }).RequirePerm(Perm.VoucherView);

        g.MapPost("/spc/limits", async (HttpContext ctx, Db db, SpcFreezeInput i) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            var note = (i.Note ?? "").Trim();
            if (note.Length == 0) throw new ErpException("Ghi căn cứ chốt giới hạn (vd. quá trình ổn định, đã loại các nhóm con có nguyên nhân rõ).");
            if (note.Length > 500) throw new ErpException("Căn cứ tối đa 500 ký tự.");
            if (i.DataFrom.Date > i.DataTo.Date) throw new ErpException("Khoảng dữ liệu: từ ngày sau đến ngày.");
            var tests = (i.Tests ?? [.. Spc.DefaultTests]).Distinct().OrderBy(t => t).ToList();
            if (tests.Count == 0 || tests.Any(t => t is < 1 or > 8)) throw new ErpException("Chọn phép kiểm trong số 1–8.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var c = await ContextAsync(conn, tx, companyId, i.PlanId, i.Criterion, i.ItemId, i.Chart);
            var subs = await SubgroupsAsync(conn, tx, companyId, c, i.DataFrom.Date, i.DataTo.Date, null, null, null);
            var excluded = (i.Excluded ?? []).Distinct().ToHashSet();
            if (excluded.FirstOrDefault(k => subs.All(s => s.Key != k)) is { } bad) throw new ErpException($"Nhóm con {bad} không thuộc khoảng dữ liệu đang chốt.");
            var used = subs.Where(s => !excluded.Contains(s.Key)).ToList();
            var lim = (Spc.IsAttribute(c.Chart) ? AttrTrial(c, used) : Trial(c, subs, excluded))
                ?? throw new ErpException(c.Chart switch
                {
                    "p" => "Chưa đủ dữ liệu để tính giới hạn (cần lô có cỡ mẫu và số đơn vị không phù hợp).",
                    "c" or "u" => "Chưa đủ dữ liệu để tính giới hạn (cần lô có số khuyết tật và số đơn vị kiểm).",
                    _ => "Cần ít nhất 2 nhóm con được tính để tính giới hạn.",
                });
            if (await conn.ExecuteScalarAsync<bool>("""
                    select exists(select 1 from qc_spc_limits where plan_id = @PlanId and criterion = @Criterion and coalesce(item_id, 0) = coalesce(@ItemId, 0) and chart = @Chart and effective_from = @d::date)
                    """, new { c.PlanId, c.Criterion, c.ItemId, c.Chart, d = i.EffectiveFrom.Date }, tx))
                throw new ErpException("Đã có bộ giới hạn hiệu lực từ ngày này — xoá bộ đó hoặc chọn ngày khác.", 409);
            var excludedJson = JsonSerializer.Serialize(subs.Where(s => excluded.Contains(s.Key)).Select(s => new { key = s.Key, no = s.No }));
            var id = await conn.ExecuteScalarAsync<int>("""
                insert into qc_spc_limits(company_id, plan_id, criterion, item_id, chart, subgroup_size, effective_from, center, ucl, lcl, disp_center, disp_ucl, disp_lcl, sigma,
                    data_from, data_to, subgroups, excluded, tests, note, created_by)
                values (@companyId, @PlanId, @Criterion, @ItemId, @Chart, @n, @eff::date, @Center, @Ucl, @Lcl, @DispCenter, @DispUcl, @DispLcl, @Sigma,
                    @df::date, @dt::date, @cnt, @excludedJson::jsonb, @tests, @note, @userId) returning id
                """, new { companyId, c.PlanId, c.Criterion, c.ItemId, c.Chart, n = Spc.IsAttribute(c.Chart) ? (int?)null : c.N, eff = i.EffectiveFrom.Date, lim.Center, lim.Ucl, lim.Lcl,
                    lim.DispCenter, lim.DispUcl, lim.DispLcl, lim.Sigma, df = i.DataFrom.Date, dt = i.DataTo.Date, cnt = used.Count, excludedJson,
                    tests = tests.Select(t => (short)t).ToArray(), note, userId }, tx);
            await Audit.WriteAsync(conn, tx, companyId, userId, "create", "qc_spc_limits", id,
                $"Chốt giới hạn {Spc.ChartName(c.Chart)} {(c.Criterion == "" ? "" : c.Criterion + " ")}từ {i.EffectiveFrom:dd'/'MM'/'yyyy}: {used.Count} nhóm con, loại {excluded.Count}");
            await tx.CommitAsync();
            return Results.Ok(new { id });
        }).RequirePerm(Perm.QcApprove);

        g.MapDelete("/spc/limits/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            // Điểm bất thường chưa xử lý của bộ giới hạn bị xoá không còn căn cứ; điểm đã đóng giữ lại làm hồ sơ.
            await conn.ExecuteAsync("delete from qc_spc_signals where limit_id = @id and status = 'open' and company_id = @companyId", new { id, companyId }, tx);
            var eff = await conn.ExecuteScalarAsync<DateTime?>("delete from qc_spc_limits where id = @id and company_id = @companyId returning effective_from::timestamp", new { id, companyId }, tx)
                ?? throw new ErpException("Không tìm thấy bộ giới hạn.", 404);
            await Audit.WriteAsync(conn, tx, companyId, userId, "delete", "qc_spc_limits", id, $"Xoá bộ giới hạn hiệu lực từ {eff:dd'/'MM'/'yyyy}");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.QcApprove);
    }

    private static List<int>? ParseTests(string? s)
    {
        if (s is null) return null;
        var list = s.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(x => int.TryParse(x, out var t) ? t : 0).Where(t => t is >= 1 and <= 8).Distinct().ToList();
        return list;
    }

    /// <summary>
    /// Kế hoạch + chỉ tiêu: cỡ nhóm con và giới hạn yêu cầu lấy theo kế hoạch hiện tại; chỉ tiêu đã bỏ khỏi kế hoạch thì theo phiếu gần nhất.
    /// Chỉ tiêu trống: biểu đồ thuộc tính p (mặc định), c hoặc u; đơn vị của c / u là đơn vị kiểm của kế hoạch.
    /// </summary>
    private static async Task<Ctx> ContextAsync(IDbConnection conn, IDbTransaction? tx, int companyId, int planId, string? criterion, int? itemId, string? chart = null)
    {
        var plan = (await conn.QueryAsync<(int Id, int? ItemId, string? DefectUnit)>("select id, item_id, defect_unit from qc_plans where id = @planId and company_id = @companyId", new { planId, companyId }, tx))
            .Cast<(int Id, int? ItemId, string? DefectUnit)?>().FirstOrDefault() ?? throw new ErpException("Không tìm thấy kế hoạch kiểm.", 404);
        var planItem = plan.ItemId;
        if (itemId is int iid && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from items where id = @iid and company_id = @companyId)", new { iid, companyId }, tx))
            throw new ErpException("Mặt hàng không thuộc đơn vị.");
        // Kế hoạch cho một mặt hàng: chỉ một mặt hàng, giới hạn chốt cho cả kế hoạch.
        if (planItem is not null) itemId = null;
        var name = (criterion ?? "").Trim();
        if (name == "") return chart is "c" or "u" ? new Ctx(planId, "", chart, 0, null, null, plan.DefectUnit, itemId) : new Ctx(planId, "", "p", 0, null, null, null, itemId);
        var c = (await conn.QueryAsync<(int N, decimal? Min, decimal? Max, string? Unit)>("""
            select subgroup_size, min_value, max_value, unit from qc_plan_criteria where plan_id = @planId and name = @name and kind = 'measure'
            """, new { planId, name }, tx)).Cast<(int N, decimal? Min, decimal? Max, string? Unit)?>().FirstOrDefault()
            ?? (await conn.QueryAsync<(int N, decimal? Min, decimal? Max, string? Unit)>("""
            select x.subgroup_size, x.min_value, x.max_value, x.unit from (
                select r.subgroup_size, r.min_value, r.max_value, r.unit, q.created_at from qc_inspection_results r join qc_inspections q on q.id = r.inspection_id where q.plan_id = @planId and r.name = @name and r.kind = 'measure'
                union all
                select r.subgroup_size, r.min_value, r.max_value, r.unit, q.created_at from qc_check_results r join qc_checks q on q.id = r.check_id where q.plan_id = @planId and r.name = @name and r.kind = 'measure'
                union all
                select r.subgroup_size, r.min_value, r.max_value, r.unit, q.created_at from qc_station_sample_results r join qc_station_samples q on q.id = r.sample_id where q.plan_id = @planId and r.name = @name and r.kind = 'measure'
            ) x order by x.created_at desc limit 1
            """, new { planId, name }, tx)).Cast<(int N, decimal? Min, decimal? Max, string? Unit)?>().FirstOrDefault()
            ?? throw new ErpException($"Kế hoạch không có chỉ tiêu định lượng \"{name}\".");
        return new Ctx(planId, name, Spc.ChartFor(c.N), c.N, c.Min, c.Max, c.Unit, itemId);
    }

    private static async Task<List<Sub>> SubgroupsAsync(IDbConnection conn, IDbTransaction? tx, int companyId, Ctx c, DateTime? from, DateTime? to, int? partnerId,
        string? source, int? workCenterId)
    {
        var p = Spc.IsAttribute(c.Chart);
        // Lô có dữ liệu cho biểu đồ thuộc tính: p — số đơn vị không phù hợp và cỡ mẫu; c / u — số khuyết tật và số đơn vị kiểm (294).
        var attrFilter = c.Chart switch { "p" => "and q.defectives is not null and q.sample_qty > 0", "c" or "u" => "and q.nonconformities is not null and q.inspected_units > 0", _ => "" };
        var sql = $"""
            select s.key, s.doc_id, s.doc, s.no, s.d, s.item_id, s.item_code, s.partner_code, s.source, s.order_code, s.work_center_code, s.n, s.measured, s.vals,
                   s.sample_qty, s.defectives, s.nonconformities, s.inspected_units, s.defect_detail from (
                select 'I' || q.id as key, q.id as doc_id, 'inspection' as doc, q.insp_no as no, coalesce(q.inspected_date, q.receipt_date)::timestamp as d, q.created_at,
                       q.item_id, i.code as item_code, pa.code as partner_code, q.partner_id, q.source, null::varchar as order_code, null::varchar as work_center_code, null::int as work_center_id,
                       {(p ? "0 as n, null::numeric as measured, null::numeric[] as vals" : "r.subgroup_size as n, r.measured, (select array_agg(v.value order by v.idx) from qc_inspection_values v where v.inspection_id = q.id and v.seq = r.seq) as vals")},
                       q.sample_qty, q.defectives, q.nonconformities, q.inspected_units,
                       (select string_agg(dr.code || ' ' || dc.count, ', ' order by dr.code) from qc_defect_counts dc join defect_reasons dr on dr.id = dc.reason_id where dc.inspection_id = q.id) as defect_detail
                from qc_inspections q join items i on i.id = q.item_id left join partners pa on pa.id = q.partner_id
                     {(p ? "" : "join qc_inspection_results r on r.inspection_id = q.id and r.name = @Criterion and r.kind = 'measure' and r.measured is not null")}
                where q.company_id = @companyId and q.plan_id = @PlanId {attrFilter}
                union all
                select 'C' || q.id, q.id, 'check', q.check_no, coalesce(q.inspected_date, q.check_date)::timestamp, q.created_at,
                       q.item_id, i.code, coalesce(pv.code, pt.code), coalesce(v.partner_id, t.partner_id), case q.kind when 'op' then 'op' else 'delivery' end, o.code, w.code, w.id,
                       {(p ? "0, null::numeric, null::numeric[]" : "r.subgroup_size, r.measured, (select array_agg(x.value order by x.idx) from qc_check_values x where x.check_id = q.id and x.seq = r.seq)")},
                       q.sample_qty, q.defectives, q.nonconformities, q.inspected_units,
                       (select string_agg(dr.code || ' ' || dc.count, ', ' order by dr.code) from qc_defect_counts dc join defect_reasons dr on dr.id = dc.reason_id where dc.check_id = q.id)
                from qc_checks q join items i on i.id = q.item_id left join production_orders o on o.id = q.order_id left join production_order_operations op on op.id = q.operation_id
                     left join work_centers w on w.id = op.work_center_id left join vouchers v on v.id = q.voucher_id left join partners pv on pv.id = v.partner_id
                     left join toll_orders t on t.id = q.toll_order_id left join partners pt on pt.id = t.partner_id
                     {(p ? "" : "join qc_check_results r on r.check_id = q.id and r.name = @Criterion and r.kind = 'measure' and r.measured is not null")}
                where q.company_id = @companyId and q.plan_id = @PlanId {attrFilter}
                union all
                -- Đo tại trạm (285): chỉ chỉ tiêu định lượng.
                select 'S' || q.id, q.id, 'sample', q.sample_no, q.sample_date::timestamp, q.at, q.item_id, i.code, null, null, 'station', o.code, w.code, w.id,
                       r.subgroup_size, r.measured, (select array_agg(x.value order by x.idx) from qc_station_sample_values x where x.sample_id = q.id and x.seq = r.seq), null::numeric, null::int,
                       null::int, null::numeric, null::text
                from qc_station_samples q join items i on i.id = q.item_id join production_orders o on o.id = q.order_id join production_order_operations op on op.id = q.operation_id
                     left join work_centers w on w.id = op.work_center_id
                     join qc_station_sample_results r on r.sample_id = q.id and r.name = @Criterion and r.kind = 'measure' and r.measured is not null
                where q.company_id = @companyId and q.plan_id = @PlanId and {(p ? "false" : "true")}
            ) s
            where (@ItemId::int is null or s.item_id = @ItemId) and (@from::date is null or s.d >= @from::date) and (@to::date is null or s.d <= @to::date)
              and (@partnerId::int is null or s.partner_id = @partnerId) and (@source::varchar is null or s.source = @source) and (@workCenterId::int is null or s.work_center_id = @workCenterId)
            order by s.d, s.created_at, s.key
            """;
        return (await conn.QueryAsync<Sub>(sql, new { companyId, c.PlanId, c.Criterion, c.ItemId, from, to, partnerId, source, workCenterId }, tx)).ToList();
    }

    private static async Task<List<LimitRow>> LimitSetsAsync(IDbConnection conn, IDbTransaction? tx, Ctx c)
        => (await conn.QueryAsync<LimitRow>("""
            select l.id, l.effective_from::timestamp as effective_from, l.center::float8 as center, l.ucl::float8 as ucl, l.lcl::float8 as lcl, l.disp_center::float8 as disp_center,
                   l.disp_ucl::float8 as disp_ucl, l.disp_lcl::float8 as disp_lcl, l.sigma::float8 as sigma, l.data_from::timestamp as data_from, l.data_to::timestamp as data_to, l.subgroups,
                   l.excluded::text as excluded, l.tests, l.note, u.full_name as created_by_name, l.created_at::timestamp as created_at
            from qc_spc_limits l left join users u on u.id = l.created_by
            where l.plan_id = @PlanId and l.criterion = @Criterion and coalesce(l.item_id, 0) = coalesce(@ItemId, 0) and l.chart = @Chart
              and (l.chart in ('p', 'c', 'u') or l.subgroup_size = @N)
            order by l.effective_from
            """, new { c.PlanId, c.Criterion, c.ItemId, c.Chart, c.N }, tx)).ToList();

    private static double[] ValuesOf(Ctx c, Sub s) => c.N <= 1 ? [(double)s.Measured!.Value] : (s.Vals ?? []).Select(v => (double)v).ToArray();

    /// <summary>Giới hạn thử của biểu đồ biến số từ các nhóm con (nhóm con bị loại: không tính, độ rộng di động qua nó cũng không tính).</summary>
    private static SpcLimits? Trial(Ctx c, IReadOnlyList<Sub> subs, IReadOnlySet<string>? excluded = null)
    {
        var ok = subs.Where(s => ValuesOf(c, s).Length == Math.Max(1, c.N)).ToList();
        if (c.N <= 1) return Spc.IndividualsLimits(ok.Select(s => excluded?.Contains(s.Key) == true ? (double?)null : (double)s.Measured!.Value).ToList());
        return Spc.SubgroupLimits(ok.Where(s => excluded?.Contains(s.Key) != true).Select(s => (IReadOnlyList<double>)ValuesOf(c, s)).ToList(), c.N);
    }

    /// <summary>Đường tâm thử của biểu đồ thuộc tính: p̄, c̄ hoặc ū.</summary>
    private static SpcLimits? AttrTrial(Ctx c, IReadOnlyList<Sub> subs)
    {
        var lots = subs.Select(s => (s.Nonconformities ?? 0, (double)(s.InspectedUnits ?? 0))).ToList();
        var center = c.Chart switch
        {
            "c" => Spc.CBar(lots),
            "u" => Spc.UBar(lots),
            _ => Spc.PBar(subs.Select(s => (s.Defectives ?? 0, (double)(s.SampleQty ?? 0))).ToList()),
        };
        return center is double x ? new SpcLimits(x, null, null, null, null, null, null) : null;
    }

    /// <summary>
    /// Dựng biểu đồ của một chỉ tiêu (hoặc biểu đồ p) theo phạm vi mặt hàng: đọc toàn bộ nhóm con và các bộ giới hạn. Dùng cho phát hiện điểm bất thường
    /// khi ghi kết quả (284): trả các điểm kèm khoá, phép kiểm vi phạm, bộ giới hạn áp dụng.
    /// </summary>
    internal static async Task<(List<Dictionary<string, object?>> Points, List<int> Tests)> ChartAsync(IDbConnection conn, IDbTransaction? tx, int companyId, int planId,
        string criterion, int? itemId, DateTime date, string? chart = null)
    {
        var c = await ContextAsync(conn, tx, companyId, planId, criterion, itemId, chart);
        var sets = await LimitSetsAsync(conn, tx, c);
        var set = sets.LastOrDefault(l => l.EffectiveFrom <= date);
        if (set is null) return ([], []);
        var tests = set.Tests.Select(t => (int)t).ToList();
        var subs = await SubgroupsAsync(conn, tx, companyId, c, null, null, null, null, null);
        return (Build(c, subs, sets, tests).Points, tests);
    }

    /// <summary>Có bộ giới hạn riêng cho mặt hàng thì giám sát theo bộ đó, không thì theo bộ chung của kế hoạch.</summary>
    internal static async Task<int?> ScopeItemAsync(IDbConnection conn, IDbTransaction? tx, int planId, string criterion, int itemId, string? chart = null)
        => await conn.ExecuteScalarAsync<bool>("select exists(select 1 from qc_spc_limits where plan_id = @planId and criterion = @criterion and item_id = @itemId and (@chart::varchar is null or chart = @chart))",
            new { planId, criterion, itemId, chart }, tx) ? itemId : null;

    private static (object Body, List<Dictionary<string, object?>> Points) Build(Ctx c, List<Sub> all, List<LimitRow> sets, List<int> tests)
    {
        var n = Math.Max(1, c.N);
        var attr = Spc.IsAttribute(c.Chart);
        var subs = attr ? all : all.Where(s => ValuesOf(c, s).Length == n).ToList();
        var skipped = all.Count - subs.Count;
        LimitRow? SetAt(DateTime d) => sets.LastOrDefault(l => l.EffectiveFrom <= d);
        var noSet = subs.Where(s => SetAt(s.D) is null).ToList();
        var trial = noSet.Count == 0 ? null : attr ? AttrTrial(c, noSet) : Trial(c, noSet);
        var excludedBy = sets.SelectMany(l => JsonSerializer.Deserialize<List<JsonElement>>(l.Excluded)!.Select(e => (Key: e.GetProperty("key").GetString()!, l.Id)))
            .GroupBy(x => x.Key).ToDictionary(x => x.Key, x => x.Last().Id);

        var points = new List<Dictionary<string, object?>>();
        var pts = new List<(double X, double Center, double Sigma)>();
        var idx = new List<int>();
        double? prev = null;
        foreach (var s in subs)
        {
            var set = SetAt(s.D);
            var lim = set is null ? trial : new SpcLimits(set.Center, set.Ucl, set.Lcl, set.DispCenter, set.DispUcl, set.DispLcl, set.Sigma);
            double x; double? disp = null; double? ucl = null, lcl = null, sigma = null, dcl = null, ducl = null, dlcl = null;
            var vals = attr ? [] : ValuesOf(c, s);
            if (c.Chart == "p")
            {
                var size = (double)s.SampleQty!.Value;
                x = (s.Defectives ?? 0) / size;
                if (lim is not null)
                {
                    var pl = Spc.PLimits(lim.Center, size);
                    (ucl, lcl, sigma) = (pl.Ucl, pl.Lcl, pl.Sigma);
                }
            }
            else if (c.Chart == "c")
            {
                x = s.Nonconformities ?? 0;
                if (lim is not null) (ucl, lcl, sigma) = Spc.CLimits(lim.Center);
            }
            else if (c.Chart == "u")
            {
                var units = (double)s.InspectedUnits!.Value;
                x = (s.Nonconformities ?? 0) / units;
                if (lim is not null) (ucl, lcl, sigma) = Spc.ULimits(lim.Center, units);
            }
            else
            {
                x = vals.Average();
                disp = c.N <= 1 ? prev is double pv ? Math.Abs(x - pv) : null : c.Chart == "xbar_r" ? Spc.Range(vals) : Spc.StdDev(vals);
                prev = x;
                if (lim is not null) (ucl, lcl, sigma, dcl, ducl, dlcl) = (lim.Ucl, lim.Lcl, (lim.Ucl - lim.Center) / 3, lim.DispCenter, lim.DispUcl, lim.DispLcl);
            }
            var dispOut = disp is double dv && ducl is double du && dlcl is double dl && Spc.DispersionOut(dv, du, dl);
            if (lim is not null && sigma is double sg) { pts.Add((x, lim.Center, sg)); idx.Add(points.Count); }
            points.Add(new()
            {
                ["key"] = s.Key, ["doc"] = s.Doc, ["doc_id"] = s.DocId, ["no"] = s.No, ["date"] = s.D, ["item_code"] = s.ItemCode, ["partner_code"] = s.PartnerCode,
                ["source"] = s.Source, ["order_code"] = s.OrderCode, ["work_center_code"] = s.WorkCenterCode,
                ["values"] = vals, ["x"] = x, ["disp"] = disp, ["sample"] = s.SampleQty, ["defectives"] = s.Defectives,
                ["nonconformities"] = s.Nonconformities, ["units"] = s.InspectedUnits, ["defect_detail"] = s.DefectDetail,
                ["cl"] = lim?.Center, ["ucl"] = ucl, ["lcl"] = lcl, ["dcl"] = dcl, ["ducl"] = ducl, ["dlcl"] = dlcl,
                ["limit_id"] = set?.Id, ["excluded_in"] = excludedBy.TryGetValue(s.Key, out var e) ? e : (int?)null,
                ["tests"] = new List<int>(), ["disp_out"] = dispOut,
            });
        }
        var hits = Spc.RunTests(pts, tests);
        for (var k = 0; k < idx.Count; k++) points[idx[k]]["tests"] = hits[k];

        // Năng lực quá trình của dữ liệu đang xem (σ trong nhóm tính lại từ chính dữ liệu này).
        object? capability = null;
        if (!attr && Trial(c, subs) is { Sigma: double sw })
        {
            var cap = Spc.Capability(subs.SelectMany(s => ValuesOf(c, s)).ToList(), sw, (double?)c.Min, (double?)c.Max);
            if (cap is not null)
                capability = new { mean = cap.Mean, sigma_within = cap.SigmaWithin, sigma_overall = cap.SigmaOverall, cp = cap.Cp, cpk = cap.Cpk, pp = cap.Pp, ppk = cap.Ppk, values = cap.Values, out_of_spec = cap.OutOfSpec };
        }
        return (new
        {
            chart = c.Chart, chart_name = Spc.ChartName(c.Chart), subgroup_size = attr ? (int?)null : n,
            // Biểu đồ c chỉ đúng khi cỡ mẫu không đổi (TCVN 9945-2): số đơn vị kiểm khác nhau thì nhắc dùng biểu đồ u.
            varying_units = c.Chart == "c" && subs.Select(s => s.InspectedUnits).Distinct().Count() > 1, criterion = c.Criterion, unit = c.Unit, min_value = c.Min, max_value = c.Max,
            item_id = c.ItemId, tests, skipped, trial = trial is null ? null : new { center = trial.Center, ucl = trial.Ucl, lcl = trial.Lcl, disp_center = trial.DispCenter, disp_ucl = trial.DispUcl, disp_lcl = trial.DispLcl, sigma = trial.Sigma, subgroups = noSet.Count },
            limits = sets.Select(l => new { l.Id, l.EffectiveFrom, l.Center, l.Ucl, l.Lcl, l.DispCenter, l.DispUcl, l.DispLcl, l.Sigma, l.DataFrom, l.DataTo, l.Subgroups,
                excluded = JsonSerializer.Deserialize<JsonElement>(l.Excluded), tests = l.Tests, l.Note, l.CreatedByName, l.CreatedAt }),
            points, capability,
            test_names = Spc.AllTests.Select(t => new { test = t, name = Spc.TestName(t) }),
        }, points);
    }
}
