using System.Data;
using System.Text.RegularExpressions;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record WorkCenterExceptionInput(DateTime Day, decimal Hours, string? Note);
public sealed record WorkCenterInput(string? Code, string? Name, int Units, decimal HoursPerShift, int Shifts, decimal Efficiency, string? WorkDays, int QueueDays,
    decimal LaborRate, decimal MachineRate, decimal OverheadRate, string? Note, bool IsActive, List<int>? AssetIds, List<WorkCenterExceptionInput>? Exceptions, int? CostJobId = null);
/// <summary>Trung tâm làm thay của công đoạn (269), giờ máy riêng.</summary>
public sealed record RoutingAltInput(int WorkCenterId, decimal SetupHours, decimal RunHours, decimal Crew = 1, int Machines = 1);
public sealed record RoutingOpInput(int Seq, string? Name, int WorkCenterId, decimal SetupHours, decimal RunHours, decimal Crew, int Machines, int MoveDays,
    string? Note, List<RoutingAltInput>? Alternatives = null, bool QcRequired = false, int? QcPlanId = null, string? PayCode = null, List<int>? ToolIds = null, int? StopSeconds = null,
    int? SamplePlanId = null, bool SampleFirst = false, int? SampleMinutes = null, bool SampleAtFinish = false, decimal? SampleEveryQty = null, bool SampleToolChange = false,
    int? SetupGroupId = null);
public sealed record RoutingInput(List<RoutingOpInput>? Operations);
public sealed record OrderOpInput(int? Id, int LineId, int Seq, string? Name, int WorkCenterId, decimal SetupHours, decimal RunHours, decimal Crew, int Machines,
    int MoveDays, string? Note, bool QcRequired = false, int? QcPlanId = null, int? SetupGroupId = null);
public sealed record OrderOpsInput(List<OrderOpInput>? Operations);
public sealed record OpDatesInput(DateTime? StartDate, DateTime? EndDate);
public sealed record OpCloseInput(bool Closed);
/// <param name="MachineHours">Để trống: giờ chuẩn (chuẩn bị ở lần báo đầu + giờ máy × (đạt + hỏng)); <paramref name="LaborHours"/> trống = giờ máy × số người.</param>
/// <param name="Rework">Số cần làm lại phát hiện ở công đoạn (272).</param>
/// <param name="IsRework">Báo cáo làm lại: số đạt, hỏng lấy từ số đang chờ làm lại của công đoạn; <paramref name="Hours"/> là giờ làm ở các công đoạn trước.</param>
/// <param name="LotNo">Công đoạn cuối: số lô / hạn dùng của lần hoàn thành thành phẩm (159).</param>
public sealed record OpReportInput(DateTime Date, decimal Good, decimal Scrap, decimal? MachineHours, decimal? LaborHours, string? Worker, string? Note,
    string? LotNo = null, DateTime? ExpiryDate = null, decimal? UnitCost = null, List<string>? Serials = null, int? BinId = null,
    decimal Rework = 0, List<QcCheckDefectInput>? Defects = null, int? AssetId = null, bool IsRework = false, List<ReworkHoursInput>? Hours = null, List<int>? ToolIds = null);
public sealed record ReworkHoursInput(int OperationId, decimal MachineHours, decimal? LaborHours);
/// <param name="ScheduleOrder">Thứ tự xếp lệnh (269); trống = giữ nguyên.</param>
/// <param name="ShiftReplan">auto: tự xếp lại giờ, ca khi xưởng báo tiến độ; manual: chỉ nhắc (291). null = giữ nguyên.</param>
/// <param name="OvertimeYearLimit">Giới hạn giờ làm thêm một năm để cảnh báo (292): 200, hoặc 300 với ngành, nghề được phép; null = giữ nguyên.</param>
public sealed record CapacitySettingsInput(int HorizonDays, string? ScheduleOrder = null, string? ShiftReplan = null, int? OvertimeYearLimit = null);

/// <summary>
/// Công đoạn sản xuất, trung tâm công việc, năng lực máy (162): danh mục trung tâm (năng lực, lịch, ngày ngoại lệ, máy gắn trung tâm, đơn giá giờ), quy
/// trình công nghệ theo mặt hàng (+ gợi ý giá thành định mức, thời gian sản xuất), công đoạn của lệnh sản xuất (sửa, lập lại lịch, dời ngày, kết thúc), báo
/// cáo công đoạn (công đoạn cuối lập báo hoàn thành), danh sách công việc theo trung tâm, tải năng lực theo trung tâm × ngày / tuần.
/// </summary>
public static class RoutingEndpoints
{
    private static string? Clean(string? s, int max, string label)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        s = s.Trim();
        if (s.Length > max) throw new ErpException($"{label} tối đa {max} ký tự.");
        return s;
    }

    private static void Money(decimal v, string label)
    {
        if (v < 0 || decimal.Round(v, 2) != v) throw new ErpException($"{label} không âm, tối đa 2 số lẻ.");
    }

    public static void Map(RouteGroupBuilder api)
    {
        MapWorkCenters(api.MapGroup("/work-centers").RequireAuthorization().CompanyScope());
        MapRoutings(api.MapGroup("/routings").RequireAuthorization().CompanyScope());
        MapOperations(api.MapGroup("/production-ops").RequireAuthorization().CompanyScope());
    }

    // ================================================================ trung tâm công việc

    private const string WcSelect = """
        select w.id, w.code, w.name, w.units, w.hours_per_shift, w.shifts, w.efficiency, w.work_days, w.queue_days, w.labor_rate, w.machine_rate,
               w.overhead_rate, w.note, w.is_active, w.plant_id, (select pl.code from plants pl where pl.id = w.plant_id) as plant_code,
               w.cost_job_id, (select j.code from jobs j where j.id = w.cost_job_id) as cost_job_code,
               round(w.units * w.hours_per_shift * w.shifts * w.efficiency / 100, 2) as daily_hours,
               (select string_agg(f.code, ', ' order by f.code) from work_center_assets a join fixed_assets f on f.id = a.asset_id where a.work_center_id = w.id) as assets,
               (select count(*) from routing_operations r where r.work_center_id = w.id)::int as routing_count
        from work_centers w
        """;

    private static void MapWorkCenters(RouteGroupBuilder g)
    {
        g.MapGet("", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync(WcSelect + " where w.company_id = @companyId order by w.code", new { companyId = ctx.CompanyId() }));
        }).RequirePerm(Perm.CatView);

        g.MapGet("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var w = await conn.QuerySingleOrDefaultAsync(WcSelect + " where w.company_id = @companyId and w.id = @id", new { companyId, id })
                ?? throw new ErpException("Không tìm thấy trung tâm công việc.", 404);
            var assets = await conn.QueryAsync("""
                select f.id, f.code, f.name, f.kind from work_center_assets a join fixed_assets f on f.id = a.asset_id where a.work_center_id = @id order by f.code
                """, new { id });
            var exceptions = await conn.QueryAsync("select day, hours, note from work_center_exceptions where work_center_id = @id order by day", new { id });
            return Results.Ok(new { center = w, assets, exceptions });
        }).RequirePerm(Perm.CatView);

        g.MapPost("", async (HttpContext ctx, Db db, WorkCenterInput i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var id = await SaveWorkCenterAsync(conn, tx, companyId, null, i);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "create", "work_centers", id, i.Code?.Trim());
            await tx.CommitAsync();
            return Results.Ok(new { id });
        }).RequirePerm(Perm.CatEdit);

        g.MapPut("/{id:int}", async (HttpContext ctx, Db db, int id, WorkCenterInput i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await SaveWorkCenterAsync(conn, tx, companyId, id, i);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "update", "work_centers", id, i.Code?.Trim());
            await tx.CommitAsync();
            return Results.Ok(new { id });
        }).RequirePerm(Perm.CatEdit);

        g.MapDelete("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var code = await conn.ExecuteScalarAsync<string?>("select code from work_centers where id = @id and company_id = @companyId for update", new { id, companyId }, tx)
                ?? throw new ErpException("Không tìm thấy trung tâm công việc.", 404);
            var used = await conn.QuerySingleAsync<(int Routing, int Orders)>("""
                select ((select count(*) from routing_operations where work_center_id = @id) + (select count(*) from routing_operation_alternatives where work_center_id = @id))::int,
                       ((select count(*) from production_order_operations where work_center_id = @id) + (select count(*) from production_operation_alternatives where work_center_id = @id))::int
                """, new { id }, tx);
            if (used.Routing + used.Orders > 0)
                throw new ErpException($"Trung tâm {code} đang dùng ở {used.Routing} công đoạn quy trình / {used.Orders} công đoạn lệnh sản xuất — chuyển sang ngừng dùng thay vì xoá.", 409);
            await conn.ExecuteAsync("delete from work_centers where id = @id", new { id }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "delete", "work_centers", id, code);
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.CatEdit);

        // Lịch năng lực từng ngày (ngày làm việc, ngoại lệ, giờ dừng máy bảo trì).
        g.MapGet("/{id:int}/calendar", async (HttpContext ctx, Db db, int id, DateTime from, DateTime to) =>
        {
            if (to < from || (to - from).TotalDays > 366) throw new ErpException("Khoảng ngày không hợp lệ (tối đa 366 ngày).");
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var cals = await RoutingStore.CalendarsAsync(conn, null, companyId, [id]);
            if (!cals.TryGetValue(id, out var cal)) throw new ErpException("Không tìm thấy trung tâm công việc.", 404);
            var ex = (await conn.QueryAsync<(DateTime Day, string? Note)>("select day::timestamp, note from work_center_exceptions where work_center_id = @id", new { id }))
                .ToDictionary(x => x.Day.Date, x => x.Note);
            var days = new List<object>();
            for (var d = from.Date; d <= to.Date; d = d.AddDays(1))
                days.Add(new { day = d, work_day = cal.IsWorkDay(d), capacity = decimal.Round(cal.Capacity(d), 2), downtime = cal.DowntimeHours(d),
                    exception = ex.ContainsKey(d), exception_note = ex.GetValueOrDefault(d), overtime = cal.OvertimeHours(d) });
            return Results.Ok(new { normal_daily = decimal.Round(cal.NormalDaily, 2), days });
        }).RequirePerm(Perm.CatView);
    }

    private static async Task<int> SaveWorkCenterAsync(Npgsql.NpgsqlConnection conn, Npgsql.NpgsqlTransaction tx, int companyId, int? id, WorkCenterInput i)
    {
        var code = Clean(i.Code, 30, "Mã trung tâm") ?? throw new ErpException("Nhập mã trung tâm công việc.");
        var name = Clean(i.Name, 200, "Tên trung tâm") ?? throw new ErpException("Nhập tên trung tâm công việc.");
        if (i.Units is < 1 or > 10000) throw new ErpException("Số máy / người từ 1 đến 10.000.");
        if (i.HoursPerShift <= 0 || i.HoursPerShift > 24 || decimal.Round(i.HoursPerShift, 2) != i.HoursPerShift) throw new ErpException("Giờ mỗi ca lớn hơn 0, tối đa 24, 2 số lẻ.");
        if (i.Shifts is < 1 or > 4) throw new ErpException("Số ca từ 1 đến 4.");
        if (i.HoursPerShift * i.Shifts > 24) throw new ErpException("Giờ mỗi ca × số ca không quá 24 giờ.");
        if (i.Efficiency <= 0 || i.Efficiency > 300 || decimal.Round(i.Efficiency, 2) != i.Efficiency) throw new ErpException("Hiệu suất lớn hơn 0, tối đa 300%.");
        var workDays = (i.WorkDays ?? "").Trim();
        if (!Regex.IsMatch(workDays, "^[01]{7}$")) throw new ErpException("Ngày làm việc trong tuần không hợp lệ.");
        if (!workDays.Contains('1')) throw new ErpException("Chọn ít nhất một ngày làm việc trong tuần.");
        if (i.QueueDays is < 0 or > 365) throw new ErpException("Ngày chờ từ 0 đến 365.");
        Money(i.LaborRate, "Đơn giá giờ công");
        Money(i.MachineRate, "Đơn giá giờ máy");
        Money(i.OverheadRate, "Đơn giá sản xuất chung / giờ máy");
        var note = Clean(i.Note, 500, "Ghi chú");
        if (id is int oid && await conn.ExecuteScalarAsync<int?>("select id from work_centers where id = @oid and company_id = @companyId for update", new { oid, companyId }, tx) is null)
            throw new ErpException("Không tìm thấy trung tâm công việc.", 404);
        if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from work_centers where company_id = @companyId and code = @code and id <> coalesce(@id, 0))",
                new { companyId, code, id }, tx))
            throw new ErpException($"Mã trung tâm {code} đã có.", 409);
        // Công đoạn quy trình / lệnh dùng nhiều máy hơn số máy mới.
        if (id is int cid)
        {
            var over = await conn.ExecuteScalarAsync<int>("""
                select (select count(*) from routing_operations where work_center_id = @cid and machines > @u) + (select count(*) from production_order_operations p
                        join production_orders o on o.id = p.order_id where p.work_center_id = @cid and p.machines > @u and o.status = 'open')
                """, new { cid, u = i.Units }, tx);
            if (over > 0) throw new ErpException($"Có {over} công đoạn dùng đồng thời nhiều hơn {i.Units} máy của trung tâm — sửa công đoạn trước.");
        }
        var assets = (i.AssetIds ?? []).Distinct().ToArray();
        if (assets.Length > 0)
        {
            var found = (await conn.QueryAsync<(int Id, string Code)>("select id, code from fixed_assets where company_id = @companyId and id = any(@assets)",
                new { companyId, assets }, tx)).ToList();
            if (found.Count != assets.Length) throw new ErpException("Có tài sản không thuộc đơn vị đang làm việc.");
            if (assets.Length > i.Units) throw new ErpException($"Gắn {assets.Length} máy nhưng trung tâm chỉ khai {i.Units} máy / người.");
            var other = await conn.ExecuteScalarAsync<string?>("""
                select string_agg(f.code || ' (' || w.code || ')', ', ') from work_center_assets a join fixed_assets f on f.id = a.asset_id
                join work_centers w on w.id = a.work_center_id where a.asset_id = any(@assets) and a.work_center_id <> coalesce(@id, 0)
                """, new { assets, id }, tx);
            if (other is not null) throw new ErpException($"Tài sản đã gắn trung tâm khác: {other}.");
        }
        var ex = i.Exceptions ?? [];
        if (ex.GroupBy(x => x.Day.Date).Any(x => x.Count() > 1)) throw new ErpException("Một ngày ngoại lệ chỉ nhập một dòng.");
        foreach (var x in ex)
            if (x.Hours < 0 || x.Hours > 24m * i.Units || decimal.Round(x.Hours, 2) != x.Hours)
                throw new ErpException($"Ngày {x.Day:dd'/'MM'/'yyyy}: giờ năng lực từ 0 đến {24 * i.Units} (24 giờ × số máy).");
        // Phân xưởng (287): vụ việc tập hợp chi phí chung của trung tâm.
        if (i.CostJobId is int cj)
        {
            if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from jobs where id = @cj and company_id = @companyId)", new { cj, companyId }, tx))
                throw new ErpException("Vụ việc chi phí chung không thuộc đơn vị.");
            if (await conn.ExecuteScalarAsync<string?>("select code from production_orders where job_id = @cj and company_id = @companyId limit 1", new { cj, companyId }, tx) is { } po)
                throw new ErpException($"Vụ việc này là vụ việc của lệnh sản xuất {po} — chọn vụ việc riêng để tập hợp chi phí chung của phân xưởng.");
        }
        var p = new { companyId, code, name, i.Units, hps = i.HoursPerShift, i.Shifts, eff = i.Efficiency, workDays, q = i.QueueDays, lr = i.LaborRate,
            mr = i.MachineRate, or = i.OverheadRate, note, active = i.IsActive, id, i.CostJobId };
        var wid = id ?? 0;
        if (id is null)
            wid = await conn.ExecuteScalarAsync<int>("""
                insert into work_centers(company_id, code, name, units, hours_per_shift, shifts, efficiency, work_days, queue_days, labor_rate, machine_rate,
                    overhead_rate, note, is_active, cost_job_id)
                values (@companyId, @code, @name, @Units, @hps, @Shifts, @eff, @workDays, @q, @lr, @mr, @or, @note, @active, @CostJobId) returning id
                """, p, tx);
        else
            await conn.ExecuteAsync("""
                update work_centers set code = @code, name = @name, units = @Units, hours_per_shift = @hps, shifts = @Shifts, efficiency = @eff, work_days = @workDays,
                    queue_days = @q, labor_rate = @lr, machine_rate = @mr, overhead_rate = @or, note = @note, is_active = @active, cost_job_id = @CostJobId
                where id = @id
                """, p, tx);
        await conn.ExecuteAsync("delete from work_center_assets where work_center_id = @wid", new { wid }, tx);
        foreach (var a in assets)
            await conn.ExecuteAsync("insert into work_center_assets(work_center_id, asset_id) values (@wid, @a)", new { wid, a }, tx);
        await conn.ExecuteAsync("delete from work_center_exceptions where work_center_id = @wid", new { wid }, tx);
        foreach (var x in ex)
            await conn.ExecuteAsync("insert into work_center_exceptions(work_center_id, day, hours, note) values (@wid, @d::date, @h, @n)",
                new { wid, d = x.Day.Date, h = x.Hours, n = Clean(x.Note, 300, "Ghi chú ngày ngoại lệ") }, tx);
        return wid;
    }

    // ================================================================ quy trình công nghệ

    private static void MapRoutings(RouteGroupBuilder g)
    {
        g.MapGet("", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select i.id as item_id, i.code as item_code, i.name as item_name, i.unit, r.plant_id, pl.code as plant_code, count(*)::int as operations, sum(r.setup_hours) as setup_hours,
                       sum(r.run_hours) as run_hours, string_agg(distinct w.code, ', ') as centers
                from routing_operations r join items i on i.id = r.item_id join work_centers w on w.id = r.work_center_id left join plants pl on pl.id = r.plant_id
                where r.company_id = @companyId group by i.id, i.code, i.name, i.unit, r.plant_id, pl.code order by i.code, pl.code nulls first
                """, new { companyId = ctx.CompanyId() }));
        }).RequirePerm(Perm.CatView);

        // plantId trống = quy trình chung.
        g.MapGet("/{itemId:int}", async (HttpContext ctx, Db db, int itemId, int? plantId) =>
        {
            await using var conn = await db.OpenAsync();
            var rows = (await conn.QueryAsync("""
                select r.seq, r.name, r.work_center_id, w.code as work_center_code, w.name as work_center_name, r.setup_hours, r.run_hours, r.crew, r.machines,
                       r.move_days, r.note, r.qc_required, r.qc_plan_id, r.pay_code, r.stop_seconds, r.sample_plan_id, r.sample_first, r.sample_minutes, r.sample_at_finish, r.sample_every_qty, r.sample_tool_change, r.setup_group_id,
                       coalesce((select array_agg(t.asset_id order by t.asset_id) from routing_operation_tools t where t.routing_operation_id = r.id), '{}') as tool_ids,
                       (select coalesce(json_agg(json_build_object('work_center_id', a.work_center_id, 'setup_hours', a.setup_hours, 'run_hours', a.run_hours, 'crew', a.crew, 'machines', a.machines) order by aw.code), '[]'::json)::text
                        from routing_operation_alternatives a join work_centers aw on aw.id = a.work_center_id where a.routing_operation_id = r.id) as alternatives
                from routing_operations r join work_centers w on w.id = r.work_center_id
                where r.company_id = @companyId and r.item_id = @itemId and r.plant_id is not distinct from @plantId order by r.seq
                """, new { companyId = ctx.CompanyId(), itemId, plantId })).ToList();
            foreach (var r in rows) r.alternatives = System.Text.Json.Nodes.JsonNode.Parse((string)r.alternatives);
            return Results.Ok(rows);
        }).RequirePerm(Perm.CatView);

        g.MapPut("/{itemId:int}", async (HttpContext ctx, Db db, int itemId, int? plantId, RoutingInput i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var item = await conn.QuerySingleOrDefaultAsync<(string Code, string Type)>("select code, item_type from items where id = @itemId and company_id = @companyId",
                new { itemId, companyId }, tx);
            if (item.Code is null) throw new ErpException("Mặt hàng không thuộc đơn vị đang làm việc.");
            if (item.Type is not ("finished" or "goods")) throw new ErpException("Quy trình công nghệ chỉ khai cho thành phẩm / hàng hoá sản xuất.");
            var ops = i.Operations ?? [];
            await ValidateOpsAsync(conn, tx, companyId, ops.Select(o => (o.Seq, o.Name, o.WorkCenterId, o.SetupHours, o.RunHours, o.Crew, o.Machines, o.MoveDays)).ToList(), true);
            await EnsureQcAsync(conn, tx, companyId, ops.Select(o => (o.Seq, o.QcRequired, o.QcPlanId)).ToList());
            // Đo kiểm tại trạm (285): kế hoạch dùng tại công đoạn.
            foreach (var o in ops) StationSampling.ValidateConfig(o.Seq, o.SamplePlanId, o.SampleFirst, o.SampleMinutes, o.SampleAtFinish, o.SampleEveryQty, o.SampleToolChange);
            var samplePlans = ops.Where(o => o.SamplePlanId is not null).Select(o => o.SamplePlanId!.Value).Distinct().ToArray();
            if (samplePlans.Length > await conn.ExecuteScalarAsync<int>("select count(*)::int from qc_plans where id = any(@samplePlans) and company_id = @companyId and usage = 'operation' and is_active", new { samplePlans, companyId }, tx))
                throw new ErpException("Kế hoạch đo tại trạm phải là kế hoạch kiểm dùng tại công đoạn, đang dùng.");
            await SetupMatrixStore.EnsureGroupsAsync(conn, tx, companyId, ops.Select(o => o.SetupGroupId));
            // Nhiều nhà máy (270): quy trình riêng chỉ dùng trung tâm của nhà máy đó.
            if (plantId is int plant)
            {
                var x = await PlantStore.ContextAsync(conn, tx, companyId) ?? throw new ErpException("Đơn vị chưa bật nhiều nhà máy.");
                var used = ops.Select(o => o.WorkCenterId).Concat(ops.SelectMany(o => o.Alternatives ?? []).Select(a => a.WorkCenterId)).Distinct().ToArray();
                if (await conn.ExecuteScalarAsync<string?>("select string_agg(code, ', ' order by code) from work_centers where id = any(@used) and plant_id is distinct from @plant", new { used, plant }, tx) is { } far)
                    throw new ErpException($"Trung tâm {far} không thuộc nhà máy {x.Get(plant).Code}.");
            }
            // Điều hành xưởng (275): mã công đoạn lương, khuôn dùng được.
            var toolIds = ops.SelectMany(o => o.ToolIds ?? []).Distinct().ToArray();
            if (toolIds.Length > await conn.ExecuteScalarAsync<int>("select count(*)::int from fixed_assets where company_id = @companyId and id = any(@toolIds) and mold_cavities is not null", new { companyId, toolIds }, tx))
                throw new ErpException("Khuôn chọn cho công đoạn phải là tài sản, công cụ đã khai là khuôn (Điều hành xưởng, thẻ Khuôn, chỉ số máy).");
            await conn.ExecuteAsync("delete from routing_operations where company_id = @companyId and item_id = @itemId and plant_id is not distinct from @plantId", new { companyId, itemId, plantId }, tx);
            foreach (var o in ops)
            {
                var alts = o.Alternatives ?? [];
                if (alts.Any(a => a.WorkCenterId == o.WorkCenterId) || alts.GroupBy(a => a.WorkCenterId).Any(x => x.Count() > 1))
                    throw new ErpException($"Công đoạn {o.Seq}: trung tâm làm thay phải khác trung tâm chính và không trùng nhau.");
                await ValidateOpsAsync(conn, tx, companyId, alts.Select((a, n) => (n + 1, (string?)o.Name, a.WorkCenterId, a.SetupHours, a.RunHours, a.Crew, a.Machines, 0)).ToList(), true, $"Công đoạn {o.Seq}, làm thay, ");
                var rid = await conn.ExecuteScalarAsync<int>("""
                    insert into routing_operations(company_id, item_id, plant_id, seq, name, work_center_id, setup_hours, run_hours, crew, machines, move_days, note, qc_required, qc_plan_id, pay_code, stop_seconds,
                        sample_plan_id, sample_first, sample_minutes, sample_at_finish, sample_every_qty, sample_tool_change, setup_group_id)
                    values (@companyId, @itemId, @plantId, @Seq, @name, @WorkCenterId, @SetupHours, @RunHours, @Crew, @Machines, @MoveDays, @note, @QcRequired, @QcPlanId, @pay, @StopSeconds,
                        @SamplePlanId, @SampleFirst, @SampleMinutes, @SampleAtFinish, @SampleEveryQty, @SampleToolChange, @SetupGroupId) returning id
                    """, new { companyId, itemId, plantId, o.Seq, o.SetupGroupId, o.SamplePlanId, o.SampleFirst, o.SampleMinutes, o.SampleAtFinish, o.SampleEveryQty, o.SampleToolChange, name = o.Name!.Trim(), o.WorkCenterId, o.SetupHours, o.RunHours, o.Crew, o.Machines, o.MoveDays,
                        note = Clean(o.Note, 500, "Ghi chú công đoạn"), o.QcRequired, QcPlanId = o.QcRequired ? o.QcPlanId : null, pay = Clean(o.PayCode, 50, "Mã công đoạn lương"), StopSeconds = o.StopSeconds is int ss ? (ss is >= 0 and <= 86400 ? ss : throw new ErpException($"Công đoạn {o.Seq}: ngưỡng dừng máy 0 đến 86.400 giây.")) : (int?)null }, tx);
                await conn.ExecuteAsync("insert into routing_operation_tools(routing_operation_id, asset_id) values (@rid, @a)", (o.ToolIds ?? []).Distinct().Select(a => new { rid, a }).ToList(), tx);
                await conn.ExecuteAsync("""
                    insert into routing_operation_alternatives(routing_operation_id, work_center_id, setup_hours, run_hours, crew, machines) values (@rid, @WorkCenterId, @SetupHours, @RunHours, @Crew, @Machines)
                    """, alts.Select(a => new { rid, a.WorkCenterId, a.SetupHours, a.RunHours, a.Crew, a.Machines }).ToList(), tx);
            }
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), ops.Count == 0 ? "delete" : "update", "routings", itemId, $"{item.Code}: {ops.Count} công đoạn");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.CatEdit);

        // Gợi ý giá thành định mức (nhân công / máy / sản xuất chung) một sản phẩm theo cỡ lô; NVL lấy từ giá định mức hiện hành nếu có.
        g.MapGet("/{itemId:int}/standard-cost", async (HttpContext ctx, Db db, int itemId, decimal lotSize, int? plantId) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var steps = (await conn.QueryAsync<RoutingStep>("""
                select r.setup_hours as "SetupHours", r.run_hours as "RunHours", r.crew as "Crew", w.labor_rate as "LaborRate", w.machine_rate as "MachineRate",
                       w.overhead_rate as "OverheadRate"
                from routing_operations r join work_centers w on w.id = r.work_center_id where r.company_id = @companyId and r.item_id = @itemId and r.plant_id is not distinct from @plantId order by r.seq
                """, new { companyId, itemId, plantId })).ToList();
            if (steps.Count == 0) throw new ErpException("Mặt hàng chưa có quy trình công nghệ.");
            var c = Routing.StandardCost(steps, lotSize);
            var current = await conn.QuerySingleOrDefaultAsync("""
                select effective_from, material, labor, machine, overhead from standard_costs
                where company_id = @companyId and item_id = @itemId and effective_from <= current_date order by effective_from desc limit 1
                """, new { companyId, itemId });
            return Results.Ok(new { labor = c.Labor, machine = c.Machine, overhead = c.Overhead, labor_hours = c.LaborHours, machine_hours = c.MachineHours, current });
        }).RequirePerm(Perm.CatView);

        // Thời gian sản xuất: lập lịch thử quy trình cho SL, lùi từ ngày cần; không kịp / không có ngày cần thì tiến từ ngày sớm nhất (mặc định hôm nay).
        g.MapGet("/{itemId:int}/lead-time", async (HttpContext ctx, Db db, int itemId, decimal quantity, DateTime? due, DateTime? start, int? plantId) =>
        {
            if (quantity <= 0) throw new ErpException("Số lượng phải lớn hơn 0.");
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var ops = (await conn.QueryAsync<(int Seq, string Name, int WcId, string WcCode, decimal Setup, decimal Run, int Machines, int Move)>("""
                select r.seq, r.name, r.work_center_id, w.code, r.setup_hours, r.run_hours, r.machines, r.move_days
                from routing_operations r join work_centers w on w.id = r.work_center_id where r.company_id = @companyId and r.item_id = @itemId and r.plant_id is not distinct from @plantId order by r.seq
                """, new { companyId, itemId, plantId })).ToList();
            if (ops.Count == 0) throw new ErpException("Mặt hàng chưa có quy trình công nghệ.");
            var cals = await RoutingStore.CalendarsAsync(conn, null, companyId, ops.Select(o => o.WcId));
            var r = Routing.Schedule(ops.Select(o => new ScheduleOp(o.Seq, cals[o.WcId], Routing.Load(o.Setup, o.Run, quantity), o.Machines, o.Move)).ToList(),
                (start ?? DateTime.Today).Date, due);
            return Results.Ok(new
            {
                late = r.Late, start = r.Ops.Min(x => x.Start), end = r.Ops.Max(x => x.End),
                operations = ops.Zip(r.Ops).Select(x => new { seq = x.First.Seq, name = x.First.Name, work_center_code = x.First.WcCode,
                    hours = Routing.Load(x.First.Setup, x.First.Run, quantity), start = x.Second.Start, end = x.Second.End }),
            });
        }).RequirePerm(Perm.CatView);
    }

    /// <summary>Công đoạn phải kiểm (272): không phải công đoạn cuối, kế hoạch kiểm thuộc đơn vị và dùng cho công đoạn.</summary>
    private static async Task EnsureQcAsync(IDbConnection conn, IDbTransaction tx, int companyId, List<(int Seq, bool Qc, int? PlanId)> ops, string prefix = "")
    {
        ProductionQuality.EnsureQcNotLast(ops.Select(o => (o.Seq, o.Qc)).ToList(), prefix);
        var plans = ops.Where(o => o.Qc && o.PlanId is not null).Select(o => o.PlanId!.Value).Distinct().ToArray();
        if (plans.Length > await conn.ExecuteScalarAsync<int>("select count(*)::int from qc_plans where id = any(@plans) and company_id = @companyId and usage = 'operation'", new { plans, companyId }, tx))
            throw new ErpException($"{prefix}Kế hoạch kiểm phải là loại dùng tại công đoạn.");
    }

    private static async Task ValidateOpsAsync(IDbConnection conn, IDbTransaction tx, int companyId,
        List<(int Seq, string? Name, int WcId, decimal Setup, decimal Run, decimal Crew, int Machines, int Move)> ops, bool activeOnly, string prefix = "")
    {
        if (ops.GroupBy(o => o.Seq).Any(x => x.Count() > 1)) throw new ErpException($"{prefix}số thứ tự công đoạn bị trùng.");
        var wcIds = ops.Select(o => o.WcId).Distinct().ToArray();
        var wcs = (await conn.QueryAsync<(int Id, string Code, int Units, bool Active)>(
            "select id, code, units, is_active from work_centers where company_id = @companyId and id = any(@wcIds)", new { companyId, wcIds }, tx)).ToDictionary(x => x.Id);
        foreach (var o in ops)
        {
            var label = $"{prefix}công đoạn {o.Seq}";
            if (o.Seq <= 0) throw new ErpException($"{prefix}số thứ tự công đoạn phải lớn hơn 0.");
            if (string.IsNullOrWhiteSpace(o.Name)) throw new ErpException($"{label}: nhập tên công đoạn.");
            if (o.Name.Trim().Length > 200) throw new ErpException($"{label}: tên tối đa 200 ký tự.");
            if (!wcs.TryGetValue(o.WcId, out var w)) throw new ErpException($"{label}: chọn trung tâm công việc của đơn vị.");
            if (activeOnly && !w.Active) throw new ErpException($"{label}: trung tâm {w.Code} đã ngừng dùng.");
            if (o.Setup < 0 || decimal.Round(o.Setup, 3) != o.Setup) throw new ErpException($"{label}: giờ chuẩn bị không âm, tối đa 3 số lẻ.");
            if (o.Run < 0 || decimal.Round(o.Run, 5) != o.Run) throw new ErpException($"{label}: giờ máy / sản phẩm không âm, tối đa 5 số lẻ.");
            if (o.Setup + o.Run <= 0) throw new ErpException($"{label}: nhập giờ chuẩn bị hoặc giờ máy / sản phẩm.");
            if (o.Crew < 0 || decimal.Round(o.Crew, 2) != o.Crew) throw new ErpException($"{label}: số người không âm, tối đa 2 số lẻ.");
            if (o.Machines < 1 || o.Machines > w.Units) throw new ErpException($"{label}: số máy dùng đồng thời từ 1 đến {w.Units} (số máy của trung tâm {w.Code}).");
            if (o.Move is < 0 or > 365) throw new ErpException($"{label}: ngày chuyển từ 0 đến 365.");
        }
    }

    // ================================================================ công đoạn của lệnh

    private sealed record OpView(int Id, int OrderId, int LineId, int Seq, string Name, int WorkCenterId, string WcCode, string WcName, decimal SetupHours,
        decimal RunHours, decimal Crew, int Machines, int MoveDays, DateTime? StartDate, DateTime? EndDate, bool ManualDates, bool Late, bool Closed, string? Note,
        string ItemCode, string ItemName, string Unit, decimal Planned, decimal Good, decimal Scrap, decimal MachineHours, decimal LaborHours, int Reports,
        int FirstSeq, int LastSeq, decimal PrevGood, string OrderCode, string OrderStatus, decimal Pending, bool QcRequired, int? QcPlanId, decimal ToCheck, bool PrevQc, decimal PrevReleased,
        int? SetupGroupId = null, decimal? ShiftSetupHours = null);

    private const string OpViewSql = """
        select p.id as "Id", p.order_id as "OrderId", p.line_id as "LineId", p.seq as "Seq", p.name as "Name", p.work_center_id as "WorkCenterId",
               w.code as "WcCode", w.name as "WcName", p.setup_hours as "SetupHours", p.run_hours as "RunHours", p.crew as "Crew", p.machines as "Machines",
               p.move_days as "MoveDays", p.start_date::timestamp as "StartDate", p.end_date::timestamp as "EndDate", p.manual_dates as "ManualDates",
               p.late as "Late", p.closed as "Closed", p.note as "Note", i.code as "ItemCode", i.name as "ItemName", i.unit as "Unit", l.quantity as "Planned",
               coalesce(r.good, 0) as "Good", coalesce(r.scrap, 0) as "Scrap", coalesce(r.mh, 0) as "MachineHours", coalesce(r.lh, 0) as "LaborHours",
               coalesce(r.n, 0)::int as "Reports",
               (select min(x.seq) from production_order_operations x where x.line_id = p.line_id) as "FirstSeq",
               (select max(x.seq) from production_order_operations x where x.line_id = p.line_id) as "LastSeq",
               (select coalesce(sum(pr.good_qty), 0) from production_operation_reports pr where pr.operation_id =
                   (select x.id from production_order_operations x where x.line_id = p.line_id and x.seq < p.seq order by x.seq desc limit 1)) as "PrevGood",
               o.code as "OrderCode", o.status as "OrderStatus", coalesce(r.pending, 0) as "Pending", p.qc_required as "QcRequired", p.qc_plan_id as "QcPlanId",
               coalesce((select sum(c.quantity) from qc_checks c where c.operation_id = p.id and c.status = 'pending'), 0) as "ToCheck", coalesce(pv.qc_required, false) as "PrevQc",
               coalesce((select sum(c.accepted_qty) from qc_checks c where c.operation_id = pv.id and c.status = 'done'), 0) as "PrevReleased",
               p.setup_group_id as "SetupGroupId", case when p.setup_group_id is not null then p.shift_setup_hours end as "ShiftSetupHours"
        from production_order_operations p join production_orders o on o.id = p.order_id join production_order_lines l on l.id = p.line_id
        join items i on i.id = l.item_id join work_centers w on w.id = p.work_center_id
        left join lateral (select x.id, x.qc_required from production_order_operations x where x.line_id = p.line_id and x.seq < p.seq order by x.seq desc limit 1) pv on true
        left join (select operation_id, sum(good_qty) as good, sum(scrap_qty) as scrap, sum(machine_hours) as mh, sum(labor_hours) as lh, count(*) as n,
                          sum(rework_qty) - coalesce(sum(good_qty + scrap_qty) filter (where rework_for_id is not null), 0) as pending
                   from production_operation_reports group by operation_id) r on r.operation_id = p.id
        """;

    private static bool Finished(OpView p) => p.Closed || p.Good + p.Scrap >= p.Planned;

    private static string State(OpView p) => p.Closed ? "closed" : p.Good + p.Scrap >= p.Planned ? "done" : p.Reports > 0 ? "running" : "waiting";

    private static bool Overdue(OpView p, DateTime today) => p.OrderStatus == "open" && !Finished(p) && p.EndDate is DateTime e && e < today;

    private static object Present(OpView p, DateTime today) => new
    {
        id = p.Id, order_id = p.OrderId, order_code = p.OrderCode, order_status = p.OrderStatus, line_id = p.LineId, seq = p.Seq, name = p.Name,
        work_center_id = p.WorkCenterId, work_center_code = p.WcCode, work_center_name = p.WcName, setup_hours = p.SetupHours, run_hours = p.RunHours, setup_group_id = p.SetupGroupId,
        crew = p.Crew, machines = p.Machines, move_days = p.MoveDays, start_date = p.StartDate, end_date = p.EndDate, manual_dates = p.ManualDates,
        late = p.Late, closed = p.Closed, note = p.Note, item_code = p.ItemCode, item_name = p.ItemName, unit = p.Unit, planned = p.Planned,
        good = p.Good, scrap = p.Scrap, remaining = Math.Max(0, p.Planned - p.Good - p.Scrap - p.Pending),
        // Công đoạn sau: SL sẵn sàng = SL đạt của công đoạn liền trước − (đạt + hỏng) đã báo ở công đoạn này; công đoạn đầu không giới hạn.
        available = p.Seq != p.FirstSeq ? Math.Max(0, (p.PrevQc ? p.PrevReleased : p.PrevGood) - p.Good - p.Scrap - p.Pending) : (decimal?)null,
        pending_rework = p.Pending, qc_required = p.QcRequired, qc_plan_id = p.QcPlanId, to_check = p.ToCheck, prev_qc = p.PrevQc,
        machine_hours = p.MachineHours, labor_hours = p.LaborHours, reports = p.Reports, is_first = p.Seq == p.FirstSeq, is_last = p.Seq == p.LastSeq,
        planned_hours = Routing.Load(p.SetupHours, p.RunHours, p.Planned),
        // Giờ chuẩn bị theo bảng giờ, ca (ma trận chuẩn bị) khi đã xếp — như lịch ngày, tải năng lực (303).
        remaining_hours = Routing.Remaining(p.ShiftSetupHours ?? p.SetupHours, p.RunHours, p.Planned, p.Good, p.Scrap, p.Reports > 0, p.Closed),
        shift_setup_hours = p.Reports > 0 || p.Closed ? null : p.ShiftSetupHours,
        state = State(p), overdue = Overdue(p, today),
    };

    /// <summary>Công đoạn + báo cáo công đoạn của một lệnh (chi tiết lệnh sản xuất).</summary>
    internal static async Task<(List<object> Ops, IEnumerable<dynamic> Reports)> OrderOperationsAsync(IDbConnection conn, int orderId)
    {
        var ops = (await conn.QueryAsync<OpView>(OpViewSql + " where p.order_id = @orderId order by l.line_no, p.seq", new { orderId })).ToList();
        var reports = await conn.QueryAsync("""
            select r.id, r.operation_id, p.seq, p.name as operation_name, w.code as work_center_code, i.code as item_code, r.report_date, r.good_qty, r.scrap_qty,
                   r.machine_hours, r.labor_hours, r.worker, r.note, r.rework_qty, r.rework_for_id is not null as is_rework, r.parent_id, r.qc_check_id, a.code as asset_code, qc.check_no, qc.status as check_status,
                   (select string_agg(dr.name || ' ' || trim_scale(d.quantity) || case d.kind when 'rework' then ' (làm lại)' else '' end, ', ' order by d.kind, dr.code) from production_report_defects d join defect_reasons dr on dr.id = d.reason_id where d.report_id = r.id) as defects,
                   r.completion_id, c.lot_no, c.expiry_date, u.full_name as created_by_name
            from production_operation_reports r join production_order_operations p on p.id = r.operation_id join work_centers w on w.id = p.work_center_id
            join production_order_lines l on l.id = p.line_id join items i on i.id = l.item_id
            left join production_completions c on c.id = r.completion_id left join users u on u.id = r.created_by left join fixed_assets a on a.id = r.asset_id
            left join qc_checks qc on qc.id = r.qc_check_id or qc.report_id = r.id
            where r.order_id = @orderId order by r.report_date, r.id
            """, new { orderId });
        return (ops.Select(o => Present(o, DateTime.Today)).ToList(), reports);
    }

    private static void MapOperations(RouteGroupBuilder g)
    {
        g.MapGet("/settings", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var st = await conn.QuerySingleOrDefaultAsync<(string? Order, string? Replan, int? OtLimit)>("select schedule_order, shift_replan, overtime_year_limit from company_settings where company_id = @c", new { c = ctx.CompanyId() });
            return Results.Ok(new { horizon_days = await HorizonAsync(conn, null, ctx.CompanyId()), schedule_order = st.Order ?? FiniteSchedule.Orders[0], shift_replan = st.Replan ?? "auto",
                overtime_year_limit = st.OtLimit ?? 200 });
        }).RequirePerm(Perm.VoucherView);

        g.MapPut("/settings", async (HttpContext ctx, Db db, CapacitySettingsInput i) =>
        {
            if (i.HorizonDays is < 1 or > 366) throw new ErpException("Số ngày xét quá tải từ 1 đến 366.");
            if (i.ScheduleOrder is not null && !FiniteSchedule.Orders.Contains(i.ScheduleOrder)) throw new ErpException("Thứ tự xếp lệnh không hợp lệ.");
            if (i.ShiftReplan is not (null or "auto" or "manual")) throw new ErpException("Cách xếp lại giờ, ca không hợp lệ.");
            if (i.OvertimeYearLimit is not (null or 200 or 300)) throw new ErpException("Giới hạn làm thêm một năm là 200 hoặc 300 giờ.");
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await conn.ExecuteAsync("""
                insert into company_settings(company_id, capacity_horizon_days, schedule_order, shift_replan, overtime_year_limit, updated_by, updated_at)
                values (@companyId, @h, coalesce(@o, 'priority,due,order'), coalesce(@r, 'auto'), coalesce(@ot, 200), @u, now())
                on conflict (company_id) do update set capacity_horizon_days = excluded.capacity_horizon_days, schedule_order = coalesce(@o, company_settings.schedule_order),
                    shift_replan = coalesce(@r, company_settings.shift_replan), overtime_year_limit = coalesce(@ot, company_settings.overtime_year_limit),
                    updated_by = excluded.updated_by, updated_at = now()
                """, new { companyId, h = i.HorizonDays, o = i.ScheduleOrder, r = i.ShiftReplan, ot = i.OvertimeYearLimit, u = ctx.UserId() });
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "update", "settings", companyId, $"Năng lực sản xuất: xét quá tải {i.HorizonDays} ngày tới{(i.ScheduleOrder is null ? "" : $", thứ tự xếp {i.ScheduleOrder}")}"
                + (i.ShiftReplan is null ? "" : i.ShiftReplan == "auto" ? ", tự xếp lại giờ, ca theo tiến độ xưởng" : ", xếp lại giờ, ca bấm tay")
                + (i.OvertimeYearLimit is int ol ? $", giới hạn làm thêm {ol} giờ / năm" : ""));
            return Results.Ok();
        }).RequirePerm(Perm.SysAdmin);

        // Danh sách công việc theo trung tâm: công đoạn của lệnh đang thực hiện (state: open — chưa xong; late — quá ngày kết thúc; all — mọi công đoạn).
        g.MapGet("", async (HttpContext ctx, Db db, int? workCenterId, DateTime? from, DateTime? to, string? state) =>
        {
            var st = state ?? "open";
            if (st is not ("open" or "late" or "all")) throw new ErpException("Lọc công đoạn không hợp lệ.");
            await using var conn = await db.OpenAsync();
            var ops = (await conn.QueryAsync<OpView>(OpViewSql + """
                 where o.company_id = @companyId and (@workCenterId::int is null or p.work_center_id = @workCenterId)
                   and (@all or (o.status = 'open' and not p.closed))
                   and (@from::date is null or p.end_date >= @from::date or p.end_date is null) and (@to::date is null or p.start_date <= @to::date)
                 order by p.start_date nulls last, o.code, l.line_no, p.seq
                """, new { companyId = ctx.CompanyId(), workCenterId, all = st == "all", from = from?.Date, to = to?.Date })).ToList();
            var today = DateTime.Today;
            return Results.Ok(ops.Where(p => st switch { "open" => !Finished(p), "late" => Overdue(p, today), _ => true }).Select(p => Present(p, today)));
        }).RequirePerm(Perm.VoucherView);

        // Sửa công đoạn của lệnh (thêm / bỏ / đổi trung tâm, giờ); thành phẩm đã có báo cáo công đoạn chỉ sửa được thông số, không thêm / bỏ / đổi thứ tự.
        g.MapPut("/orders/{id:int}", async (HttpContext ctx, Db db, int id, OrderOpsInput i) =>
        {
            var companyId = ctx.CompanyId();
            var ops = i.Operations ?? [];
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var code = await LockOpenOrderAsync(conn, tx, companyId, id);
            var lines = (await conn.QueryAsync<(int Id, string Code)>("""
                select l.id, i.code from production_order_lines l join items i on i.id = l.item_id where l.order_id = @id
                """, new { id }, tx)).ToDictionary(x => x.Id, x => x.Code);
            if (ops.Any(o => !lines.ContainsKey(o.LineId))) throw new ErpException("Công đoạn không thuộc thành phẩm của lệnh.");
            var existing = (await conn.QueryAsync<(int Id, int LineId, int Seq, bool Reported)>("""
                select p.id, p.line_id, p.seq, exists(select 1 from production_operation_reports r where r.operation_id = p.id)
                from production_order_operations p where p.order_id = @id
                """, new { id }, tx)).ToList();
            if (ops.Any(o => o.Id is int oid && !existing.Any(e => e.Id == oid && e.LineId == o.LineId))) throw new ErpException("Công đoạn không thuộc lệnh.");
            foreach (var (lineId, itemCode) in lines)
            {
                var mine = ops.Where(o => o.LineId == lineId).ToList();
                await ValidateOpsAsync(conn, tx, companyId, mine.Select(o => (o.Seq, o.Name, o.WorkCenterId, o.SetupHours, o.RunHours, o.Crew, o.Machines, o.MoveDays)).ToList(),
                    false, $"{itemCode}: ");
                await EnsureQcAsync(conn, tx, companyId, mine.Select(o => (o.Seq, o.QcRequired, o.QcPlanId)).ToList(), $"{itemCode}: ");
                await SetupMatrixStore.EnsureGroupsAsync(conn, tx, companyId, mine.Select(o => o.SetupGroupId), activeOnly: false);
                var old = existing.Where(e => e.LineId == lineId).ToList();
                if (old.Any(e => e.Reported))
                {
                    var same = old.Count == mine.Count && old.All(e => mine.Any(m => m.Id == e.Id && m.Seq == e.Seq));
                    if (!same) throw new ErpException($"{itemCode} đã có báo cáo công đoạn — chỉ sửa thông số công đoạn, không thêm / bỏ / đổi thứ tự (xoá báo cáo trước).");
                }
            }
            var keep = ops.Where(o => o.Id is not null).Select(o => o.Id!.Value).ToArray();
            await conn.ExecuteAsync("delete from production_order_operations where order_id = @id and not (id = any(@keep))", new { id, keep }, tx);
            // Đổi số thứ tự: cộng tạm một số lớn để không trùng (line_id, seq) giữa chừng.
            await conn.ExecuteAsync("update production_order_operations set seq = seq + 1000000 where order_id = @id", new { id }, tx);
            foreach (var o in ops)
            {
                var p = new { id, o.LineId, o.Seq, name = o.Name!.Trim(), o.WorkCenterId, o.SetupHours, o.RunHours, o.Crew, o.Machines, o.MoveDays,
                    note = Clean(o.Note, 500, "Ghi chú công đoạn"), o.QcRequired, QcPlanId = o.QcRequired ? o.QcPlanId : null, oid = o.Id, o.SetupGroupId };
                if (o.Id is null)
                    await conn.ExecuteAsync("""
                        insert into production_order_operations(order_id, line_id, seq, name, work_center_id, setup_hours, run_hours, crew, machines, move_days, note, qc_required, qc_plan_id, setup_group_id)
                        values (@id, @LineId, @Seq, @name, @WorkCenterId, @SetupHours, @RunHours, @Crew, @Machines, @MoveDays, @note, @QcRequired, @QcPlanId, @SetupGroupId)
                        """, p, tx);
                else
                    await conn.ExecuteAsync("""
                        update production_order_operations set seq = @Seq, name = @name, work_center_id = @WorkCenterId, setup_hours = @SetupHours, run_hours = @RunHours,
                            crew = @Crew, machines = @Machines, move_days = @MoveDays, note = @note, qc_required = @QcRequired, qc_plan_id = @QcPlanId, setup_group_id = @SetupGroupId,
                            -- Đổi trung tâm / nhóm / giờ chuẩn bị: giờ chuẩn bị theo bảng giờ, ca cũ không còn đúng, dùng giờ quy trình tới lần xếp sau (303).
                            shift_setup_hours = case when work_center_id = @WorkCenterId and setup_group_id is not distinct from @SetupGroupId and setup_hours = @SetupHours then shift_setup_hours end,
                            shift_setup_from = case when work_center_id = @WorkCenterId and setup_group_id is not distinct from @SetupGroupId and setup_hours = @SetupHours then shift_setup_from end
                        where id = @oid
                        """, p, tx);
            }
            foreach (var lineId in lines.Keys)
            {
                await QcCheckStore.SyncOperationsAsync(conn, tx, companyId, lineId);
                await QcCheckStore.EnsureProgressAsync(conn, tx, lineId);
            }
            // Đổi giờ / trung tâm: bỏ giờ từng ngày đã xếp; trung tâm vừa chọn làm chính thì thôi là trung tâm làm thay.
            await conn.ExecuteAsync("""
                delete from production_operation_days d using production_order_operations p where p.id = d.operation_id and p.order_id = @id;
                update production_order_operations set shift_pin_at = null, shift_pin_set_at = null, shift_pin_overlap = false where order_id = @id and shift_pin_at is not null;
                delete from production_operation_alternatives a using production_order_operations p where p.id = a.operation_id and p.order_id = @id and a.work_center_id = p.work_center_id
                """, new { id }, tx);
            await RoutingStore.ScheduleOrderAsync(conn, tx, companyId, id);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "operations", "production_orders", id, $"{code}: {ops.Count} công đoạn");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);

        // Lập lại lịch toàn bộ công đoạn (bỏ các ngày đã dời tay).
        g.MapPost("/orders/{id:int}/schedule", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var code = await LockOpenOrderAsync(conn, tx, companyId, id);
            await RoutingStore.ScheduleOrderAsync(conn, tx, companyId, id, resetManual: true);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "schedule", "production_orders", id, code);
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);

        // Dời ngày một công đoạn (giữ khi lập lại lịch tự động); để trống cả hai = trả về lịch tự động.
        g.MapPut("/{opId:int}/dates", async (HttpContext ctx, Db db, int opId, OpDatesInput i) =>
        {
            var companyId = ctx.CompanyId();
            if ((i.StartDate is null) != (i.EndDate is null)) throw new ErpException("Nhập cả ngày bắt đầu và ngày kết thúc (hoặc để trống cả hai để lập lịch tự động).");
            if (i.StartDate is DateTime s && i.EndDate is DateTime e && e.Date < s.Date) throw new ErpException("Ngày kết thúc không được trước ngày bắt đầu.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var op = await OpAsync(conn, tx, companyId, opId);
            var code = await LockOpenOrderAsync(conn, tx, companyId, op.OrderId);
            if (i.StartDate is null)
            {
                await conn.ExecuteAsync("update production_order_operations set manual_dates = false, shift_pin_at = null, shift_pin_set_at = null, shift_pin_overlap = false where id = @opId", new { opId }, tx);
                await RoutingStore.ScheduleOrderAsync(conn, tx, companyId, op.OrderId);
            }
            else
                await conn.ExecuteAsync("update production_order_operations set start_date = @s::date, end_date = @e::date, manual_dates = true, shift_pin_at = null, shift_pin_set_at = null, shift_pin_overlap = false where id = @opId; delete from production_operation_days where operation_id = @opId",
                    new { opId, s = i.StartDate.Value.Date, e = i.EndDate!.Value.Date }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "op-dates", "production_orders", op.OrderId,
                i.StartDate is null ? $"{code} công đoạn {op.Seq}: lập lịch tự động" : $"{code} công đoạn {op.Seq}: {i.StartDate:dd'/'MM'/'yyyy} – {i.EndDate:dd'/'MM'/'yyyy}");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);

        // Kết thúc công đoạn dù chưa đủ SL (không còn tải) / mở lại.
        g.MapPost("/{opId:int}/close", async (HttpContext ctx, Db db, int opId, OpCloseInput i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var op = await OpAsync(conn, tx, companyId, opId);
            var code = await LockOpenOrderAsync(conn, tx, companyId, op.OrderId);
            await conn.ExecuteAsync("update production_order_operations set closed = @c where id = @opId", new { opId, c = i.Closed }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "op-close", "production_orders", op.OrderId,
                $"{code} công đoạn {op.Seq}: {(i.Closed ? "kết thúc" : "mở lại")}");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);

        // Báo cáo công đoạn; công đoạn cuối có SL đạt → lập báo hoàn thành thành phẩm (lô / hạn dùng).
        g.MapPost("/{opId:int}/reports", async (HttpContext ctx, Db db, TradeService trade, ILoggerFactory logs, int opId, OpReportInput i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            // Công đoạn có khuôn khai ở quy trình (275): báo ở văn phòng cũng phải ghi khuôn đã dùng (khi bật điều hành xưởng), để đếm số lần dập.
            if (!i.IsRework && await ShopfloorStore.OnAsync(conn, tx, companyId))
            {
                var allowed = (await conn.QueryAsync<(int Id, string Code)>("select f.id, f.code from routing_operation_tools t join fixed_assets f on f.id = t.asset_id where t.routing_operation_id = order_op_routing(@opId) order by f.code", new { opId }, tx)).ToList();
                if (allowed.Count > 0 && (i.ToolIds is not { Count: > 0 } ids || !ids.All(x => allowed.Any(a => a.Id == x))))
                    throw new ErpException($"Công đoạn dùng khuôn {string.Join(" hoặc ", allowed.Select(a => a.Code))}: chọn khuôn đã dùng.");
            }
            var (rid, completionId, receipt, mh, lh, signals) = await CreateReportAsync(conn, tx, trade, companyId, ctx.UserId(), opId, i);
            await tx.CommitAsync();
            // Trả kết nối trước khi gửi thông báo (tự mở kết nối, gửi thư / đẩy có thể chậm) — không giữ hai kết nối cùng lúc.
            await tx.DisposeAsync();
            await conn.DisposeAsync();
            if (receipt?.PendingRequestId is long rq) await ApprovalEndpoints.NotifyBatchAsync(db, companyId, [rq], logs.CreateLogger("Approval"));
            return Results.Ok(new { id = rid, completion_id = completionId, receipt_no = receipt?.VoucherNo, receipt_note = receipt?.Note, machine_hours = mh, labor_hours = lh, spc_signals = signals });
        }).RequirePerm(Perm.VoucherEdit);

        g.MapDelete("/reports/{rid:int}", async (HttpContext ctx, Db db, int rid) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var r = await conn.QuerySingleOrDefaultAsync<(int OrderId, int OperationId, int LineId, int Seq, DateTime Date, int? CompletionId, string Code, int? CheckId, int? ParentId, string? Decided)>("""
                select r.order_id, r.operation_id, p.line_id, p.seq, r.report_date::timestamp, r.completion_id, o.code, r.qc_check_id, r.parent_id, (select c.check_no from qc_checks c where c.report_id = r.id and c.status = 'done')
                from production_operation_reports r join production_order_operations p on p.id = r.operation_id join production_orders o on o.id = r.order_id
                where r.id = @rid and o.company_id = @companyId
                """, new { rid, companyId }, tx);
            if (r.OrderId == 0) throw new ErpException("Không tìm thấy báo cáo công đoạn.", 404);
            if (r.CheckId is not null) throw new ErpException("Dòng này do kết luận kiểm lập. Muốn bỏ thì huỷ kết luận của phiếu kiểm.", 409);
            if (r.ParentId is not null) throw new ErpException("Giờ này thuộc một báo cáo làm lại. Xoá báo cáo làm lại đó.", 409);
            if (r.Decided is not null) throw new ErpException($"Báo cáo đã kiểm ở phiếu {r.Decided}. Huỷ kết luận phiếu kiểm trước.", 409);
            await conn.ExecuteAsync("select 1 from production_orders where id = @id for update", new { id = r.OrderId }, tx);
            await ProductionOrderEndpoints.EnsureMonthOpenAsync(conn, tx, companyId, r.Date);
            await conn.ExecuteAsync("delete from production_operation_reports where id = @rid", new { rid }, tx);
            if (r.CompletionId is int cid) await CompletionReceipts.DeleteCompletionAsync(conn, tx, companyId, cid);
            await QcCheckStore.EnsureProgressAsync(conn, tx, r.LineId);
            await SpcSignals.EvaluateDayAsync(conn, tx, companyId, r.OperationId, r.Date);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "delete-operation-report", "production_orders", r.OrderId,
                $"{r.Code} công đoạn {r.Seq} {r.Date:dd'/'MM'/'yyyy}");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);

        // Tải năng lực theo trung tâm × ngày / tuần.
        g.MapGet("/capacity", async (HttpContext ctx, Db db, DateTime? from, DateTime? to, string? bucket, int? workCenterId, bool? includePlanned) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var (f, t) = await RangeAsync(conn, companyId, from, to);
            var b = bucket ?? "day";
            if (b is not ("day" or "week")) throw new ErpException("Gộp theo ngày hoặc tuần.");
            var (rows, cals) = await RoutingStore.LoadAsync(conn, null, companyId, f, t, workCenterId, includePlanned ?? false);
            var centers = (await conn.QueryAsync<(int Id, string Code, string Name, bool Active)>(
                "select id, code, name, is_active from work_centers where company_id = @companyId and (@workCenterId::int is null or id = @workCenterId) order by code",
                new { companyId, workCenterId })).ToList();
            var buckets = Buckets(f, t, b);
            return Results.Ok(new
            {
                from = f, to = t, bucket = b,
                buckets = buckets.Select(x => new { from = x.From, to = x.To }),
                centers = centers.Where(c => c.Active || rows.Any(r => r.WorkCenterId == c.Id)).Select(c =>
                {
                    var cal = cals[c.Id];
                    var mine = rows.Where(r => r.WorkCenterId == c.Id).ToList();
                    var cells = buckets.Select(x =>
                    {
                        decimal cap = 0;
                        for (var d = x.From; d <= x.To; d = d.AddDays(1)) cap += cal.Capacity(d);
                        var load = mine.Sum(r => r.Days.Where(kv => kv.Key >= x.From && kv.Key <= x.To).Sum(kv => kv.Value));
                        return new { capacity = decimal.Round(cap, 2), load = decimal.Round(load, 2), percent = cap > 0 ? decimal.Round(load * 100 / cap, 1) : (decimal?)null,
                            over = load > cap };
                    }).ToList();
                    return new
                    {
                        id = c.Id, code = c.Code, name = c.Name, normal_daily = decimal.Round(cal.NormalDaily, 2), cells,
                        capacity = decimal.Round(buckets.Sum(x => Enumerable.Range(0, (x.To - x.From).Days + 1).Sum(i => cal.Capacity(x.From.AddDays(i)))), 2),
                        load = decimal.Round(mine.Sum(r => r.Days.Where(kv => kv.Key >= f && kv.Key <= t).Sum(kv => kv.Value)), 2), overdue = decimal.Round(mine.Where(r => r.Overdue).Sum(r => r.Remaining), 2),
                        over_count = cells.Count(x => x.over),
                    };
                }),
            });
        }).RequirePerm(Perm.VoucherView);

        // Các công đoạn gây tải cho một trung tâm trong khoảng ngày.
        // anchor: ngày đầu của bảng tải (mốc rải giờ / dồn quá hạn) để số của ô khớp bảng.
        g.MapGet("/capacity/detail", async (HttpContext ctx, Db db, int workCenterId, DateTime from, DateTime to, bool? includePlanned, DateTime? anchor) =>
        {
            if (to < from || (to - from).TotalDays > 366) throw new ErpException("Khoảng ngày không hợp lệ (tối đa 366 ngày).");
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var (rows, _) = await RoutingStore.LoadAsync(conn, null, companyId, from.Date, to.Date, workCenterId, includePlanned ?? false, anchor);
            return Results.Ok(rows.Select(r => new
            {
                source = r.Source, order_id = r.OrderId, order_code = r.OrderCode, operation_id = r.OperationId, seq = r.Seq, name = r.OpName,
                item_code = r.ItemCode, item_name = r.ItemName, planned = r.Planned, good = r.Done, start_date = r.Start, end_date = r.End, late = r.Late,
                overdue = r.Overdue, remaining_hours = r.Remaining, load = decimal.Round(r.Days.Values.Sum(), 2),
                setup_hours = r.SetupHours, routing_setup_hours = r.RoutingSetupHours,
            }).Where(x => x.load > 0).OrderBy(x => x.start_date).ThenBy(x => x.order_code));
        }).RequirePerm(Perm.VoucherView);
    }

    internal static async Task<int> HorizonAsync(IDbConnection conn, IDbTransaction? tx, int companyId) =>
        await conn.ExecuteScalarAsync<int?>("select capacity_horizon_days from company_settings where company_id = @companyId", new { companyId }, tx) ?? 14;

    private static async Task<(DateTime From, DateTime To)> RangeAsync(IDbConnection conn, int companyId, DateTime? from, DateTime? to)
    {
        var f = (from ?? DateTime.Today).Date;
        var t = (to ?? f.AddDays(await HorizonAsync(conn, null, companyId) - 1)).Date;
        if (t < f || (t - f).TotalDays > 366) throw new ErpException("Khoảng ngày không hợp lệ (tối đa 366 ngày).");
        return (f, t);
    }

    private static List<(DateTime From, DateTime To)> Buckets(DateTime from, DateTime to, string bucket)
    {
        var r = new List<(DateTime, DateTime)>();
        if (bucket == "day")
        {
            for (var d = from; d <= to; d = d.AddDays(1)) r.Add((d, d));
            return r;
        }
        // Tuần bắt đầu thứ 2; tuần đầu / cuối cắt theo khoảng ngày.
        var s = from;
        while (s <= to)
        {
            var e = s.AddDays((7 - ((int)s.DayOfWeek + 6) % 7) - 1);
            if (e > to) e = to;
            r.Add((s, e));
            s = e.AddDays(1);
        }
        return r;
    }

    private sealed record OpCore(int Id, int OrderId, int LineId, int Seq, decimal SetupHours, decimal RunHours, decimal Crew, bool Closed);

    internal sealed record ReportResult(int Id, int? CompletionId, CompletionReceipts.Created? Receipt, decimal MachineHours, decimal LaborHours, List<object> SpcSignals);

    /// <summary>Ghi một báo cáo công đoạn (kiểm, báo hoàn thành ở công đoạn cuối, lý do hỏng, phiếu chờ kiểm). Dùng chung cho màn văn phòng và trạm ở xưởng (274).</summary>
    internal static async Task<ReportResult> CreateReportAsync(Npgsql.NpgsqlConnection conn, Npgsql.NpgsqlTransaction tx, TradeService trade, int companyId, int userId, int opId, OpReportInput i)
    {
        if (new[] { i.Good, i.Scrap, i.Rework }.Any(v => v < 0 || decimal.Round(v, 3) != v)) throw new ErpException("SL đạt, hỏng, cần làm lại không âm, tối đa 3 số lẻ.");
        if (i.IsRework && (i.Rework > 0 || i.Good + i.Scrap <= 0)) throw new ErpException("Báo cáo làm lại: nhập số làm lại đạt hoặc hỏng. Chưa đạt mà còn sửa được thì chưa báo.");
        if (!i.IsRework && i.Hours is { Count: > 0 }) throw new ErpException("Giờ ở công đoạn khác chỉ ghi cho báo cáo làm lại.");
        foreach (var h in new[] { i.MachineHours, i.LaborHours }.Concat((i.Hours ?? []).SelectMany(x => new[] { x.MachineHours, x.LaborHours })).OfType<decimal>())
            if (h < 0 || decimal.Round(h, 3) != h) throw new ErpException("Giờ máy / giờ công không âm, tối đa 3 số lẻ.");
        var op = await OpAsync(conn, tx, companyId, opId);
        var o = await conn.QuerySingleAsync<(string Code, string Status, DateTime OrderDate)>(
            "select code, status, order_date::timestamp from production_orders where id = @id for update", new { id = op.OrderId }, tx);
        if (o.Status != "open") throw new ErpException($"Lệnh {o.Code} không còn đang thực hiện — mở lại lệnh trước khi báo cáo công đoạn.");
        if (op.Closed) throw new ErpException($"Công đoạn {op.Seq} đã kết thúc — mở lại công đoạn trước khi báo cáo.");
        if (i.Date.Date < o.OrderDate) throw new ErpException("Ngày báo cáo không được trước ngày lập lệnh.");
        if (i.Date.Date > (DateTime.Today > ShopfloorStore.VnNow().Date ? DateTime.Today : ShopfloorStore.VnNow().Date)) throw new ErpException("Ngày báo cáo không được sau hôm nay.");
        await ProductionOrderEndpoints.EnsureMonthOpenAsync(conn, tx, companyId, i.Date.Date);
        var first = !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from production_operation_reports where operation_id = @opId)", new { opId }, tx);
        // Làm lại không có giờ chuẩn: để trống là 0.
        var (sm, sl) = i.IsRework ? (0, 0) : Routing.Suggest(op.SetupHours, op.RunHours, op.Crew, i.Good, i.Scrap + i.Rework, first);
        var mh = i.MachineHours ?? sm;
        var lh = i.LaborHours ?? (i.MachineHours is decimal m ? decimal.Round(m * op.Crew, 3) : sl);
        if (i.Good + i.Scrap + i.Rework <= 0 && mh + lh <= 0) throw new ErpException("Nhập SL đạt / hỏng hoặc giờ máy / giờ công.");
        if (i.AssetId is int aid && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from work_center_assets a join production_order_operations p on p.work_center_id = a.work_center_id where p.id = @opId and a.asset_id = @aid)", new { opId, aid }, tx))
            throw new ErpException("Máy không thuộc trung tâm của công đoạn.");
        var line = await conn.QuerySingleAsync<(string Code, decimal Planned, decimal Completed, bool TrackLot, bool TrackExpiry, int LastSeq)>("""
            select i.code, l.quantity, coalesce((select sum(c.quantity) from production_completions c where c.line_id = l.id), 0), i.track_lot, i.track_expiry,
                   (select max(seq) from production_order_operations x where x.line_id = l.id)
            from production_order_lines l join items i on i.id = l.item_id where l.id = @LineId
            """, new { op.LineId }, tx);
        int? completionId = null;
        CompletionReceipts.Created? receipt = null;
        if (op.Seq == line.LastSeq && i.Good > 0)
        {
            if (line.Completed + i.Good > line.Planned)
                throw new ErpException($"{line.Code}: vượt số lượng kế hoạch (còn {Math.Max(0, line.Planned - line.Completed):0.###}) — sản xuất thêm thì sửa lệnh tăng số lượng trước.");
            var cl = new CompletionLineInput(op.LineId, i.Good, Clean(i.Note, 300, "Ghi chú"), i.LotNo, i.ExpiryDate, i.UnitCost, i.Serials, i.BinId);
            completionId = await ProductionOrderEndpoints.InsertCompletionAsync(conn, tx, companyId, op.OrderId, i.Date.Date, cl, line.Code, line.TrackLot,
                line.TrackExpiry, userId);
            receipt = await CompletionReceipts.CreateAsync(conn, tx, trade, companyId, userId, completionId.Value, cl);
        }
        var rid = await conn.ExecuteScalarAsync<int>("""
            insert into production_operation_reports(order_id, operation_id, report_date, good_qty, scrap_qty, rework_qty, rework_for_id, asset_id, machine_hours, labor_hours, worker, note,
                completion_id, created_by)
            values (@OrderId, @opId, @d::date, @g, @sc, @Rework, @reworkFor, @AssetId, @mh, @lh, @worker, @note, @completionId, @u) returning id
            """, new { op.OrderId, opId, d = i.Date.Date, g = i.Good, sc = i.Scrap, i.Rework, reworkFor = i.IsRework ? opId : (int?)null, i.AssetId, mh, lh, worker = Clean(i.Worker, 200, "Tổ / người làm"),
                note = Clean(i.Note, 300, "Ghi chú"), completionId, u = userId }, tx);
        await QcCheckStore.SaveDefectsAsync(conn, tx, companyId, rid, i.Scrap, i.Rework, (i.Defects ?? []).Select(x => (x.Kind ?? "", x.ReasonId, x.Quantity)).ToList());
        // Khuôn dùng (275): số lần dập = số làm / số sản phẩm mỗi lần dập.
        if (i.ToolIds is { Count: > 0 } tids)
        {
            var tools = (await conn.QueryAsync<(int Id, decimal Cav)>("select id, mold_cavities from fixed_assets where company_id = @companyId and id = any(@ids) and mold_cavities is not null",
                new { companyId, ids = tids.Distinct().ToArray() }, tx)).ToList();
            if (tools.Count != tids.Distinct().Count()) throw new ErpException("Khuôn không thuộc đơn vị hoặc chưa khai là khuôn.");
            await conn.ExecuteAsync("insert into production_report_tools(report_id, asset_id, shots) values (@rid, @Id, @shots)",
                tools.Select(t => new { rid, t.Id, shots = decimal.Round((i.Good + i.Scrap + i.Rework) / t.Cav, 2) }).ToList(), tx);
        }
        // Làm lại quay về công đoạn trước: mỗi công đoạn một dòng giờ, đi theo báo cáo này.
        foreach (var x in (i.Hours ?? []).Where(x => x.MachineHours + (x.LaborHours ?? 0) > 0))
            if (await conn.ExecuteAsync("""
                    insert into production_operation_reports(order_id, operation_id, report_date, machine_hours, labor_hours, worker, note, rework_for_id, parent_id, created_by)
                    select p.order_id, p.id, @d::date, @MachineHours, coalesce(@LaborHours::numeric, round(@MachineHours * p.crew, 3)), @worker, @note, @opId, @rid, @u from production_order_operations p where p.id = @OperationId and p.line_id = @LineId and p.seq < @Seq
                    """, new { d = i.Date.Date, x.MachineHours, x.LaborHours, worker = Clean(i.Worker, 200, "Tổ / người làm"), note = $"Làm lại cho công đoạn {op.Seq}", opId, rid, u = userId, x.OperationId, op.LineId, op.Seq }, tx) == 0)
                throw new ErpException("Giờ làm lại chỉ ghi ở công đoạn đứng trước, cùng thành phẩm.");
        await QcCheckStore.SyncOperationsAsync(conn, tx, companyId, op.LineId);
        await QcCheckStore.EnsureProgressAsync(conn, tx, op.LineId);
        // Tỷ lệ hỏng công đoạn (295): báo cáo làm lại không đổi số của lần làm đầu.
        var signals = i.IsRework ? [] : await SpcSignals.EvaluateDayAsync(conn, tx, companyId, opId, i.Date.Date);
        await Audit.WriteAsync(conn, tx, companyId, userId, "operation-report", "production_orders", op.OrderId,
            $"{o.Code} công đoạn {op.Seq} {i.Date:dd'/'MM'/'yyyy}: {(i.IsRework ? "làm lại " : "")}đạt {i.Good:0.###}, hỏng {i.Scrap:0.###}{(i.Rework > 0 ? $", cần làm lại {i.Rework:0.###}" : "")}, giờ máy {mh:0.###}, giờ công {lh:0.###}");
        return new(rid, completionId, receipt, mh, lh, signals);
    }

    private static async Task<OpCore> OpAsync(IDbConnection conn, IDbTransaction tx, int companyId, int opId) =>
        await conn.QuerySingleOrDefaultAsync<OpCore>("""
            select p.id as "Id", p.order_id as "OrderId", p.line_id as "LineId", p.seq as "Seq", p.setup_hours as "SetupHours", p.run_hours as "RunHours",
                   p.crew as "Crew", p.closed as "Closed"
            from production_order_operations p join production_orders o on o.id = p.order_id where p.id = @opId and o.company_id = @companyId
            """, new { opId, companyId }, tx) ?? throw new ErpException("Không tìm thấy công đoạn.", 404);

    private static async Task<string> LockOpenOrderAsync(IDbConnection conn, IDbTransaction tx, int companyId, int id)
    {
        var o = await conn.QuerySingleOrDefaultAsync<(string Code, string Status)>(
            "select code, status from production_orders where id = @id and company_id = @companyId for update", new { id, companyId }, tx);
        if (o.Code is null) throw new ErpException("Không tìm thấy lệnh sản xuất.", 404);
        if (o.Status != "open") throw new ErpException($"Lệnh {o.Code} không còn đang thực hiện — mở lại lệnh trước.");
        return o.Code;
    }
}
