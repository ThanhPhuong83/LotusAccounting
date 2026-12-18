using System.Data;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Xếp giờ, ca (289): từ lịch ngày đang lưu và các ca khai cho trung tâm (điều hành xưởng), đặt công đoạn vào giờ trong ca theo thứ tự xếp lệnh của đơn vị.
/// Lập lại mỗi lần lưu lịch, dời công đoạn, hoặc người dùng bấm Xếp giờ, ca. Trung tâm không có ca thì công đoạn không có giờ (chỉ lịch ngày).
/// Xưởng báo tiến độ (291): trigger ghi <c>shift_replan_events</c>; đơn vị đặt tự động thì tác vụ nền "shift-replan" xếp lại (<see cref="ReplanDueAsync"/>).
/// </summary>
public static class ShiftPlanStore
{

    /// <summary>Ca của ngày làm việc (lịch trung tâm) cộng khung làm thêm giờ ngoài ca (292, kèm số máy 298) — làm thêm cả ngày nghỉ.</summary>
    internal static Func<int, DateTime, IReadOnlyList<ShiftWindow>> Windows(ShiftCalendar sc, IReadOnlyDictionary<int, WorkCalendar> cals)
        => (center, day) => [.. sc.Windows(center, day, day, d => cals[center].PlannedCapacity(d) > 0).Select(w => new ShiftWindow(w.Code, w.Shift.Window, w.Shift.BreakMinutes, w.Shift.Breaks, w.Shift.Lanes))];

    /// <summary>Lập lại toàn bộ giờ, ca của đơn vị (trong giao dịch của người gọi). Trả số công đoạn có giờ và số công đoạn không vừa ca.</summary>
    public static async Task<(int Placed, int Spilled)> RebuildAsync(IDbConnection conn, IDbTransaction tx, int companyId)
    {
        var nowVn = ShopfloorStore.VnNow();
        var today = nowVn.Date;
        // Thay đổi từ xưởng đã có lúc bắt đầu: lần xếp này đã tính, xoá khi xong (dòng ghi sau vẫn giữ cho lần sau).
        var seen = (await conn.QueryAsync<long>("select id from shift_replan_events where company_id = @companyId", new { companyId }, tx)).ToArray();
        var (ops, cells, cals, order) = await ScheduleEndpoints.DayPlanAsync(conn, tx, companyId, today);
        var sc = await ShiftCalendar.LoadAsync(conn, tx, companyId, from: today);
        var ids = ops.Select(o => o.Id).ToArray();
        await conn.ExecuteAsync("""
            delete from production_operation_slots s using production_order_operations p join production_orders o on o.id = p.order_id where s.operation_id = p.id and o.company_id = @companyId;
            update production_order_operations p set planned_start_at = null, planned_end_at = null, shift_spill = false, shift_overrun = false, shift_setup_hours = null, shift_setup_from = null
            from production_orders o
            where o.id = p.order_id and o.company_id = @companyId and (p.planned_start_at is not null or p.shift_spill or p.shift_overrun or p.shift_setup_hours is not null);
            delete from shift_replan_events where id = any(@seen)
            """, new { companyId, seen }, tx);
        var withShift = ops.Where(o => sc.HasShifts(o.CenterId) && cals.ContainsKey(o.CenterId)).ToList();
        if (withShift.Count > 0)
        {
            // Thứ tự chuỗi như lịch ngày (ưu tiên / ngày phải xong / ngày lệnh theo tuỳ chọn đơn vị).
            var chains = FiniteSchedule.Order(withShift.GroupBy(o => (o.OrderId, o.LineId)).Select(g => new FiniteChain(g.Key.LineId, g.Key.OrderId, g.First().Priority, g.First().OrderDate, g.First().Due, [])), order)
                .Select((c, k) => (c.Key, k)).ToDictionary(x => x.Key, x => x.k);
            var prev = withShift.GroupBy(o => o.LineId).SelectMany(g => g.OrderBy(o => o.Seq).Select((o, k) => (o.Id, Prev: k == 0 ? (int?)null : g.OrderBy(x => x.Seq).ElementAt(k - 1).Id)))
                .ToDictionary(x => x.Id, x => x.Prev);
            var running = await RunningAsync(conn, tx, companyId);
            // Ghim trên bảng giờ, ca (293).
            var pins = (await conn.QueryAsync<(int Id, DateTime At, DateTime? Set, bool Overlap)>("select id, shift_pin_at, shift_pin_set_at, shift_pin_overlap from production_order_operations where id = any(@ids) and shift_pin_at is not null",
                new { ids }, tx)).ToDictionary(x => x.Id);
            // Chuẩn bị theo thứ tự (301): nhóm của công đoạn chưa báo số; giờ chuẩn bị đã nằm trong giờ còn lại (lần xếp trước, chưa có thì quy trình — OpRow.SetupUsed).
            var matrix = await SetupMatrixStore.LoadAsync(conn, tx, companyId);
            var input = withShift.Select(o => new ShiftOp(o.Id, chains[o.LineId], o.Seq, prev[o.Id], o.CenterId, Math.Max(1, o.Machines), cells.GetValueOrDefault(o.Id) ?? [],
                running.TryGetValue(o.Id, out var run) ? run.Start : null, running.TryGetValue(o.Id, out var r2) ? r2.Minutes : 0,
                pins.TryGetValue(o.Id, out var pin) ? ShopfloorStore.Vn(pin.At) : null, pin.Set, pin.Overlap,
                o.Reported ? null : o.SetupGroup, o.Reported ? 0 : o.SetupUsed, o.Setup)).ToList();
            var result = ShiftPlan.Run(input, Windows(sc, cals), c => cals[c].Spec.Units, c => cals[c].Spec.Efficiency, nowVn, matrix);
            foreach (var r in result)
            {
                await conn.ExecuteAsync("""
                    update production_order_operations set planned_start_at = @s, planned_end_at = @e, shift_spill = @Spill, shift_overrun = @Overrun,
                        shift_setup_hours = @SetupHours, shift_setup_from = @SetupFrom where id = @OpId
                    """,
                    new { s = r.Start is DateTime a ? ShopfloorStore.Utc(a) : (DateTime?)null, e = r.End is DateTime b ? ShopfloorStore.Utc(b) : (DateTime?)null, r.Spill, r.Overrun, r.OpId,
                        SetupHours = r.SetupHours is decimal sh ? decimal.Round(sh, 3) : (decimal?)null, r.SetupFrom }, tx);
                if (r.Slots.Count > 0)
                    await conn.ExecuteAsync("insert into production_operation_slots(operation_id, start_at, end_at, shift_code, lanes) values (@OpId, @s, @e, @Shift, @Lanes)",
                        r.Slots.Select(x => new { x.OpId, s = ShopfloorStore.Utc(x.Start), e = ShopfloorStore.Utc(x.End), x.Shift, x.Lanes }).ToList(), tx);
                // Công đoạn ghim xếp hết giờ: lịch ngày theo giờ đã xếp, để bảng lịch, tải năng lực khớp bảng giờ, ca.
                if (r.PinDays is { Count: > 0 } pd && r.Left <= 0)
                {
                    await conn.ExecuteAsync("""
                        update production_order_operations set start_date = @s::date, end_date = @e::date where id = @OpId;
                        delete from production_operation_days where operation_id = @OpId
                        """, new { r.OpId, s = pd.Keys.Min(), e = pd.Keys.Max() }, tx);
                    await conn.ExecuteAsync("insert into production_operation_days(operation_id, day, hours) values (@OpId, @day::date, @hours)",
                        pd.Where(x => x.Value > 0).Select(x => new { r.OpId, day = x.Key, hours = x.Value }).ToList(), tx);
                }
            }
            await conn.ExecuteAsync("update company_settings set shift_plan_at = now() where company_id = @companyId", new { companyId }, tx);
            return (result.Count(r => r.Slots.Count > 0), result.Count(r => r.Spill));
        }
        await conn.ExecuteAsync("update company_settings set shift_plan_at = now() where company_id = @companyId", new { companyId }, tx);
        return (0, 0);
    }

    /// <summary>Lượt làm còn mở ở trạm theo công đoạn: giờ bắt đầu sớm nhất (giờ Việt Nam), phút máy đã chạy tới bây giờ (bỏ lúc tạm dừng, cộng các trạm).</summary>
    private static async Task<Dictionary<int, (DateTime Start, double Minutes)>> RunningAsync(IDbConnection conn, IDbTransaction tx, int companyId)
    {
        var runs = (await conn.QueryAsync<(int Id, int Op, DateTime Started)>("""
            select id, operation_id, started_at from shopfloor_runs where company_id = @companyId and status <> 'done'
            """, new { companyId }, tx)).ToList();
        if (runs.Count == 0) return [];
        var events = (await conn.QueryAsync<(int Run, string Kind, DateTime At)>("select run_id, kind, at from shopfloor_run_events where run_id = any(@ids)",
            new { ids = runs.Select(r => r.Id).ToArray() }, tx)).ToLookup(e => e.Run);
        var now = DateTime.UtcNow;
        return runs.GroupBy(r => r.Op).ToDictionary(g => g.Key, g => (ShopfloorStore.Vn(g.Min(r => r.Started)),
            g.Sum(r => r.Started >= now ? 0 : Oee.Running(r.Started, now, events[r.Id].Select(e => (e.Kind, e.At))).Sum(x => x.Minutes))));
    }

    /// <summary>
    /// Tác vụ nền "shift-replan": các đơn vị đặt tự động xếp lại có thay đổi từ xưởng thì xếp lại giờ, ca. Lịch đang có người lưu (khoá xếp lịch) thì để lần sau.
    /// </summary>
    public static async Task<int> ReplanDueAsync(Db db, CancellationToken ct)
    {
        await using var conn = await db.OpenAsync(ct);
        var due = (await conn.QueryAsync<int>("""
            select distinct e.company_id from shift_replan_events e join company_settings s on s.company_id = e.company_id where s.shift_replan = 'auto'
            """)).ToList();
        var n = 0;
        var failed = new List<string>();
        foreach (var companyId in due)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                await using var tx = await conn.BeginTransactionAsync(ct);
                if (!await conn.ExecuteScalarAsync<bool>("select pg_try_advisory_xact_lock(hashtext('schedule:' || @companyId))", new { companyId }, tx)) continue;
                await RebuildAsync(conn, tx, companyId);
                await tx.CommitAsync(ct);
                n++;
            }
            catch (Exception e) when (e is not OperationCanceledException) { failed.Add($"đơn vị {companyId}: {e.Message}"); }
        }
        // Một đơn vị lỗi không chặn các đơn vị khác; báo lỗi gộp để nhật ký lỗi ghi lại.
        if (failed.Count > 0) throw new InvalidOperationException($"Xếp lại giờ, ca lỗi ở {failed.Count} đơn vị ({n} đơn vị đã xếp): " + string.Join("; ", failed));
        return n;
    }

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/production-ops").RequireAuthorization().CompanyScope();

        g.MapPost("/schedule/shifts", async (HttpContext ctx, Db db) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await conn.ExecuteAsync("select pg_advisory_xact_lock(hashtext('schedule:' || @companyId))", new { companyId }, tx);
            var (placed, spilled) = await RebuildAsync(conn, tx, companyId);
            await Audit.WriteAsync(conn, tx, companyId, userId, "schedule", "production_orders", 0, $"Xếp giờ, ca: {placed} công đoạn, {spilled} không vừa ca");
            await tx.CommitAsync();
            return Results.Ok(new { placed, spilled });
        }).RequirePerm(Perm.VoucherEdit);

        // Bảng giờ, ca: các trung tâm có ca, khung ca và các đoạn giờ của công đoạn trong khoảng ngày.
        g.MapGet("/board/shifts", async (HttpContext ctx, Db db, DateTime? from, int? days, int? plantId) =>
        {
            var companyId = ctx.CompanyId();
            var today = ShopfloorStore.VnNow().Date;
            var n = days ?? 1;
            if (n is < 1 or > 7) throw new ErpException("Bảng giờ, ca xem từ 1 đến 7 ngày.");
            var f = (from ?? today).Date;
            var t = f.AddDays(n);
            await using var conn = await db.OpenAsync();
            var cals = await RoutingStore.CalendarsAsync(conn, null, companyId);
            var sc = await ShiftCalendar.LoadAsync(conn, null, companyId, from: f, to: t);
            var centers = (await conn.QueryAsync<(int Id, string Code, string Name, int Units, bool Seq)>("""
                select id, code, name, units, setup_sequence from work_centers where company_id = @companyId and is_active and (@plantId::int is null or plant_id = @plantId) order by code
                """, new { companyId, plantId })).Where(c => sc.HasShifts(c.Id)).ToList();
            var slots = await conn.QueryAsync("""
                select s.operation_id, s.start_at, s.end_at, s.shift_code, s.lanes, p.work_center_id, p.seq, p.name as operation_name, o.id as order_id, o.code as order_code, o.priority,
                       i.code as item_code, p.shift_spill, p.shift_overrun, p.planned_start_at, p.planned_end_at, p.end_date,
                       exists(select 1 from shopfloor_runs r where r.operation_id = p.id and r.status <> 'done') as running, p.shift_pin_at, p.shift_pin_overlap,
                       p.setup_hours, p.shift_setup_hours, gt.code as setup_group, gf.code as setup_from
                from production_operation_slots s join production_order_operations p on p.id = s.operation_id join production_orders o on o.id = p.order_id
                join production_order_lines l on l.id = p.line_id join items i on i.id = l.item_id
                left join setup_groups gt on gt.id = p.setup_group_id left join setup_groups gf on gf.id = p.shift_setup_from
                where o.company_id = @companyId and s.end_at > @fu and s.start_at < @tu and (@plantId::int is null or o.plant_id = @plantId)
                order by s.start_at
                """, new { companyId, fu = ShopfloorStore.Utc(f), tu = ShopfloorStore.Utc(t), plantId });
            return Results.Ok(new
            {
                from = f, to = t, now = ShopfloorStore.VnNow(),
                plan_at = await conn.ExecuteScalarAsync<DateTime?>("select shift_plan_at from company_settings where company_id = @companyId", new { companyId }),
                replan = await conn.ExecuteScalarAsync<string?>("select shift_replan from company_settings where company_id = @companyId", new { companyId }) ?? "auto",
                // Thay đổi từ xưởng chưa xếp lại (291): số lần, lần đầu.
                pending = await conn.QuerySingleAsync<(int Count, DateTime? First)>("select count(*)::int, min(at) from shift_replan_events where company_id = @companyId", new { companyId }) is var pe
                    ? new { count = pe.Count, first = pe.First } : null,
                overrun = await conn.QueryAsync("""
                    select o.code as order_code, p.seq, p.name as operation_name, w.code as center_code, p.planned_start_at as started_at
                    from production_order_operations p join production_orders o on o.id = p.order_id join work_centers w on w.id = p.work_center_id
                    where o.company_id = @companyId and p.shift_overrun and (@plantId::int is null or o.plant_id = @plantId) order by o.code, p.seq
                    """, new { companyId, plantId }),
                centers = centers.Select(c => new
                {
                    id = c.Id, code = c.Code, name = c.Name, units = c.Units, setup_sequence = c.Seq,
                    // Ca của ngày làm việc + khung làm thêm giờ (292, overtime = true).
                    windows = sc.Windows(c.Id, f, t.AddDays(-1), d => cals.TryGetValue(c.Id, out var cal) && cal.PlannedCapacity(d) > 0)
                        .Select(w => new { code = w.Code, start = w.Shift.Window.Start, end = w.Shift.Window.End, breaks = (w.Shift.Breaks ?? []).Select(b => new { start = b.Start, end = b.End }),
                            overtime = w.Code == Overtime.Code, lanes = w.Shift.Lanes }),
                }),
                slots = slots.Select(s => new
                {
                    s.operation_id, start = ShopfloorStore.Vn((DateTime)s.start_at), end = ShopfloorStore.Vn((DateTime)s.end_at), s.shift_code, s.lanes, s.work_center_id, s.seq, s.operation_name,
                    s.order_id, s.order_code, s.priority, s.item_code, spill = (bool)s.shift_spill, running = (bool)s.running,
                    planned_start = s.planned_start_at is DateTime ps ? ShopfloorStore.Vn(ps) : (DateTime?)null, planned_end = s.planned_end_at is DateTime pe ? ShopfloorStore.Vn(pe) : (DateTime?)null,
                    pin_at = s.shift_pin_at is DateTime pa ? ShopfloorStore.Vn(pa) : (DateTime?)null, pin_overlap = s.shift_pin_at is not null && (bool)s.shift_pin_overlap,
                    // Chuẩn bị theo thứ tự (301): nhóm, nhóm của việc liền trước trên máy, giờ chuẩn bị đã dùng / của quy trình.
                    s.setup_group, s.setup_from, setup_hours = (decimal?)s.shift_setup_hours, routing_setup_hours = (decimal)s.setup_hours,
                }),
                no_shift_centers = await conn.ExecuteScalarAsync<int>("""
                    select count(distinct p.work_center_id)::int from production_order_operations p join production_orders o on o.id = p.order_id
                    where o.company_id = @companyId and o.status = 'open' and not p.closed and p.start_date is not null
                      and not exists(select 1 from shopfloor_shift_centers c where c.work_center_id = p.work_center_id)
                    """, new { companyId }),
            });
        }).RequirePerm(Perm.VoucherView);
    }
}
