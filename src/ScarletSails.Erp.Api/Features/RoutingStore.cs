using System.Data;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Công đoạn sản xuất (162) — phần dùng chung: lịch năng lực trung tâm công việc (ngày làm việc, ngày lễ của đơn vị, ngày ngoại lệ, giờ dừng máy bảo trì của
/// TSCĐ gắn trung tâm, làm thêm giờ ngoài ca), chụp quy trình công nghệ vào lệnh sản xuất, lập lịch công đoạn của lệnh, ngày bắt đầu sản xuất cho MRP, tải theo trung tâm × ngày.
/// </summary>
public static class RoutingStore
{
    private sealed record WcRow(int Id, string Code, string Name, int Units, decimal HoursPerShift, int Shifts, decimal Efficiency, string WorkDays, int QueueDays);

    public sealed record OpRow(int Id, int OrderId, int LineId, int Seq, string Name, int WorkCenterId, decimal SetupHours, decimal RunHours, decimal Crew,
        int Machines, int MoveDays, DateTime? StartDate, DateTime? EndDate, bool ManualDates, bool Late, bool Closed, string? Note);

    internal const string OpCols = """
        p.id as "Id", p.order_id as "OrderId", p.line_id as "LineId", p.seq as "Seq", p.name as "Name", p.work_center_id as "WorkCenterId",
        p.setup_hours as "SetupHours", p.run_hours as "RunHours", p.crew as "Crew", p.machines as "Machines", p.move_days as "MoveDays",
        p.start_date::timestamp as "StartDate", p.end_date::timestamp as "EndDate", p.manual_dates as "ManualDates", p.late as "Late", p.closed as "Closed",
        p.note as "Note"
        """;

    /// <summary>Lịch năng lực các trung tâm của đơn vị (tất cả nếu <paramref name="ids"/> null).</summary>
    public static async Task<Dictionary<int, WorkCalendar>> CalendarsAsync(IDbConnection conn, IDbTransaction? tx, int companyId, IEnumerable<int>? ids = null)
    {
        var idArr = ids?.Distinct().ToArray();
        var wcs = (await conn.QueryAsync<WcRow>("""
            select id as "Id", code as "Code", name as "Name", units as "Units", hours_per_shift as "HoursPerShift", shifts as "Shifts", efficiency as "Efficiency",
                   work_days as "WorkDays", queue_days as "QueueDays"
            from work_centers where company_id = @companyId and (@idArr::int[] is null or id = any(@idArr))
            """, new { companyId, idArr }, tx)).ToList();
        var holidays = (await conn.QueryAsync<DateTime>(
            "select d::timestamp from company_settings, unnest(holidays) d where company_id = @companyId", new { companyId }, tx)).ToList();
        var wcIds = wcs.Select(w => w.Id).ToArray();
        var ex = (await conn.QueryAsync<(int WcId, DateTime Day, decimal Hours)>(
            "select work_center_id, day::timestamp, hours from work_center_exceptions where work_center_id = any(@wcIds)", new { wcIds }, tx)).ToLookup(x => x.WcId);
        // Giờ dừng máy (160): lệnh bảo trì chưa huỷ của TSCĐ gắn trung tâm; đang dừng chưa có giờ kết thúc thì tính đến hết hôm nay (hoặc hết ngày bắt đầu).
        var today = DateTime.Today;
        var down = (await conn.QueryAsync<(int WcId, DateTime Start, DateTime? End)>("""
            select a.work_center_id, o.downtime_start, o.downtime_end
            from work_center_assets a join maintenance_orders o on o.asset_id = a.asset_id
            where a.work_center_id = any(@wcIds) and o.status <> 'cancelled' and o.downtime_start is not null
            """, new { wcIds }, tx)).ToLookup(x => x.WcId);
        // Làm thêm giờ ngoài ca (292): giờ làm thêm từng ngày cộng vào năng lực.
        var ot = (await ShiftCalendar.OvertimeAsync(conn, tx, companyId, wcIds)).ToLookup(x => x.Center);
        return wcs.ToDictionary(w => w.Id, w => new WorkCalendar(
            new WorkCenterSpec(w.Id, w.Code, w.Units, w.HoursPerShift, w.Shifts, w.Efficiency, w.WorkDays, w.QueueDays), holidays,
            ex[w.Id].ToDictionary(x => x.Day.Date, x => x.Hours),
            down[w.Id].Select(x => new Downtime(x.Start, x.End ?? (x.Start.Date > today ? x.Start.Date : today).AddDays(1))), Overtime.ByDay(ot[w.Id]), Overtime.UnitsByDay(ot[w.Id], w.Units)));
    }

    /// <summary>Chụp quy trình công nghệ hiện hành của thành phẩm vào công đoạn của dòng lệnh.</summary>
    public static async Task SnapshotAsync(IDbConnection conn, IDbTransaction tx, int companyId, int orderId, int lineId, int itemId, int? plantId = null)
    {
        await conn.ExecuteAsync($"""
            insert into production_order_operations(order_id, line_id, seq, name, work_center_id, setup_hours, run_hours, crew, machines, move_days, note, qc_required, qc_plan_id, setup_group_id)
            select @orderId, @lineId, seq, name, work_center_id, setup_hours, run_hours, crew, machines, move_days, note, qc_required, qc_plan_id, setup_group_id
            from routing_operations r where company_id = @companyId and item_id = @itemId and {PlantStore.RoutingAt("r", "@plantId")} order by seq;
            insert into production_operation_alternatives(operation_id, work_center_id, setup_hours, run_hours, crew, machines)
            select p.id, a.work_center_id, a.setup_hours, a.run_hours, a.crew, a.machines
            from routing_operations r join routing_operation_alternatives a on a.routing_operation_id = r.id join production_order_operations p on p.line_id = @lineId and p.seq = r.seq
            where r.company_id = @companyId and r.item_id = @itemId and {PlantStore.RoutingAt("r", "@plantId")}
            """, new { companyId, orderId, lineId, itemId, plantId }, tx);
    }

    /// <summary>
    /// Lập lịch công đoạn của lệnh: mỗi thành phẩm một chuỗi công đoạn, lùi từ ngày hoàn thành dự kiến (không có thì tiến từ ngày lệnh); công đoạn người dùng
    /// đã dời ngày giữ nguyên trừ khi <paramref name="resetManual"/>.
    /// </summary>
    public static async Task ScheduleOrderAsync(IDbConnection conn, IDbTransaction tx, int companyId, int orderId, bool resetManual = false)
    {
        var o = await conn.QuerySingleAsync<(DateTime OrderDate, DateTime? DueDate)>(
            "select order_date::timestamp, due_date::timestamp from production_orders where id = @orderId", new { orderId }, tx);
        var ops = (await conn.QueryAsync<OpRow>($"select {OpCols} from production_order_operations p where p.order_id = @orderId order by p.line_id, p.seq",
            new { orderId }, tx)).ToList();
        if (ops.Count == 0) return;
        var qty = (await conn.QueryAsync<(int Id, decimal Qty)>("select id, quantity from production_order_lines where order_id = @orderId", new { orderId }, tx))
            .ToDictionary(x => x.Id, x => x.Qty);
        var cals = await CalendarsAsync(conn, tx, companyId, ops.Select(p => p.WorkCenterId));
        foreach (var line in ops.GroupBy(p => p.LineId))
        {
            var list = line.OrderBy(p => p.Seq).ToList();
            var r = Routing.Schedule(list.Select(p => new ScheduleOp(p.Seq, cals[p.WorkCenterId], Routing.Load(p.SetupHours, p.RunHours, qty[line.Key]), p.Machines, p.MoveDays))
                .ToList(), o.OrderDate, o.DueDate);
            foreach (var (p, s) in list.Zip(r.Ops))
            {
                if (p.ManualDates && !resetManual) continue;
                await conn.ExecuteAsync("""
                    update production_order_operations set start_date = @s::date, end_date = @e::date, late = @late, manual_dates = false, shift_pin_at = null, shift_pin_set_at = null, shift_pin_overlap = false where id = @id;
                    delete from production_operation_days where operation_id = @id
                    """, new { s = s.Start, e = s.End, late = r.Late, id = p.Id }, tx);
            }
        }
    }

    /// <summary>Ngày bắt đầu sản xuất (gồm ngày chờ) để xong <paramref name="qty"/> trước ngày cần — dùng cho MRP; mặt hàng không có quy trình trả null.</summary>
    public static async Task<Func<int, int?, decimal, DateTime, DateTime?>> MrpReleaseAsync(IDbConnection conn, IDbTransaction? tx, int companyId)
    {
        var rows = (await conn.QueryAsync<(int ItemId, int? PlantId, int? WcPlant, int Seq, int WcId, decimal Setup, decimal Run, int Machines, int Move)>("""
            select r.item_id, r.plant_id, w.plant_id, r.seq, r.work_center_id, r.setup_hours, r.run_hours, r.machines, r.move_days
            from routing_operations r join work_centers w on w.id = r.work_center_id where r.company_id = @companyId order by r.item_id, r.seq
            """, new { companyId }, tx)).ToLookup(x => (x.ItemId, x.PlantId));
        if (rows.Count == 0) return (_, _, _, _) => null;
        var cals = await CalendarsAsync(conn, tx, companyId);
        return (itemId, plantId, qty, need) =>
        {
            // Quy trình riêng của nhà máy; không có thì quy trình chung nếu chạy trên trung tâm của nhà máy đó (như PlantStore.RoutingAt).
            var ops = rows[(itemId, plantId)].ToList();
            if (ops.Count == 0 && plantId is not null) { ops = rows[(itemId, null)].ToList(); if (ops.Any(x => x.WcPlant != plantId)) return null; }
            if (ops.Count == 0) return null;
            Routing.Backward(ops.Select(x => new ScheduleOp(x.Seq, cals[x.WcId], Routing.Load(x.Setup, x.Run, qty), x.Machines, x.Move)).ToList(), need, out var first);
            return first;
        };
    }

    /// <summary>
    /// Lệnh đang thực hiện đã xếp theo giờ máy còn trống (269): ngày xong của từng thành phẩm (dòng lệnh), ngày bắt đầu phần còn phải làm của từng lệnh. Chỉ xét công đoạn
    /// chưa xong; lịch đã qua ngày <paramref name="today"/> mà chưa xong thì không còn đúng nên bỏ. Lệnh chưa xếp không có ở đây, nơi gọi dùng ngày ghi trên lệnh.
    /// </summary>
    public static async Task<(Dictionary<int, DateTime> Finish, Dictionary<int, DateTime> Start)> PlacedDatesAsync(IDbConnection conn, IDbTransaction? tx, int companyId, DateTime today)
    {
        var rows = (await conn.QueryAsync<(int OrderId, int LineId, DateTime Start, DateTime End)>("""
            select p.order_id, p.line_id, min(p.start_date)::timestamp, max(p.end_date)::timestamp
            from production_order_operations p join production_orders o on o.id = p.order_id join production_order_lines l on l.id = p.line_id
            where o.company_id = @companyId and o.status = 'open' and not p.closed and p.start_date is not null
              and coalesce((select sum(r.good_qty + r.scrap_qty) from production_operation_reports r where r.operation_id = p.id), 0) < l.quantity
            group by p.order_id, p.line_id
            having bool_or(exists(select 1 from production_operation_days d where d.operation_id = p.id))
            """, new { companyId }, tx)).Where(r => r.End >= today.Date).ToList();
        return (rows.ToDictionary(r => r.LineId, r => r.End), rows.GroupBy(r => r.OrderId).ToDictionary(g => g.Key, g => g.Min(r => r.Start)));
    }

    public sealed record LoadRow(string Source, int? OrderId, string OrderCode, int? OperationId, int Seq, string OpName, int WorkCenterId, string ItemCode,
        string ItemName, decimal Planned, decimal Done, DateTime Start, DateTime End, decimal Remaining, bool Late, bool Overdue, Dictionary<DateTime, decimal> Days,
        decimal? SetupHours = null, decimal? RoutingSetupHours = null);

    /// <summary>
    /// Tải các trung tâm trong khoảng ngày: giờ còn phải làm của công đoạn chưa kết thúc thuộc lệnh đang thực hiện (rải theo lịch công đoạn từ ngày mốc;
    /// công đoạn kết thúc trước ngày mốc là quá hạn, dồn vào ngày mốc), tuỳ chọn thêm lệnh sản xuất dự kiến chưa chuyển của lần chạy MRP gần nhất (lập lịch
    /// theo quy trình hiện hành). Ngày mốc mặc định = ngày đầu khoảng; xem chi tiết một ô truyền ngày đầu của cả bảng để số khớp.
    /// </summary>
    public static async Task<(List<LoadRow> Rows, Dictionary<int, WorkCalendar> Calendars)> LoadAsync(IDbConnection conn, IDbTransaction? tx, int companyId,
        DateTime from, DateTime to, int? workCenterId, bool includePlanned, DateTime? anchor = null)
    {
        var a = (anchor ?? from).Date;
        if (a > from) a = from;
        Dictionary<DateTime, decimal> Window(Dictionary<DateTime, decimal> days) => days.Where(kv => kv.Key >= from.Date && kv.Key <= to.Date)
            .ToDictionary(kv => kv.Key, kv => kv.Value);
        var cals = await CalendarsAsync(conn, tx, companyId);
        var ops = (await conn.QueryAsync<(int Id, int OrderId, string Code, int Seq, string Name, int WcId, decimal Setup, decimal Run, int Machines,
            DateTime? Start, DateTime? End, bool Late, bool Closed, decimal Planned, string ItemCode, string ItemName, decimal Good, decimal Scrap, bool Reported, decimal? ShiftSetup)>("""
            select p.id, p.order_id, o.code, p.seq, p.name, p.work_center_id, p.setup_hours, p.run_hours, p.machines,
                   p.start_date::timestamp, p.end_date::timestamp, p.late, p.closed, l.quantity, i.code, i.name,
                   coalesce(r.good, 0), coalesce(r.scrap, 0), r.op is not null, case when p.setup_group_id is not null then p.shift_setup_hours end
            from production_order_operations p join production_orders o on o.id = p.order_id join production_order_lines l on l.id = p.line_id
            join items i on i.id = l.item_id
            left join (select operation_id as op, sum(good_qty) as good, sum(scrap_qty) as scrap from production_operation_reports group by operation_id) r on r.op = p.id
            where o.company_id = @companyId and o.status = 'open' and not p.closed and p.start_date is not null and p.start_date <= @to::date
              and (@workCenterId::int is null or p.work_center_id = @workCenterId)
            """, new { companyId, to, workCenterId }, tx)).ToList();
        var plans = await ScheduleEndpoints.DaysAsync(conn, tx, ops.Select(p => p.Id).ToArray());
        var rows = new List<LoadRow>();
        foreach (var p in ops)
        {
            // Giờ chuẩn bị theo bảng giờ, ca lần xếp gần nhất (ma trận chuẩn bị, 303), chưa có thì của quy trình — như lịch ngày.
            var rem = Routing.Remaining(p.ShiftSetup ?? p.Setup, p.Run, p.Planned, p.Good, p.Scrap, p.Reported, p.Closed);
            if (rem <= 0) continue;
            var days = Window(Routing.Allocate(new LoadOp(p.Id, cals[p.WcId], p.Machines, p.Start!.Value, p.End!.Value, rem), plans.GetValueOrDefault(p.Id), a, to, out var overdue));
            if (days.Count == 0) continue;
            rows.Add(new LoadRow("order", p.OrderId, p.Code, p.Id, p.Seq, p.Name, p.WcId, p.ItemCode, p.ItemName, p.Planned, p.Good, p.Start.Value, p.End.Value,
                rem, p.Late, overdue, days, p.Reported ? null : p.ShiftSetup, p.Setup));
        }
        if (includePlanned)
        {
            var planned = (await conn.QueryAsync<(int Seq, int ItemId, string ItemCode, string ItemName, decimal Qty, DateTime Release, DateTime Need, DateTime RunDate, int? PlantId)>("""
                select p.seq, p.item_id, i.code, i.name, p.quantity, p.release_date::timestamp, p.need_date::timestamp, r.run_date::timestamp, p.plant_id
                from mrp_planned_orders p join mrp_runs r on r.id = p.run_id join items i on i.id = p.item_id
                where p.run_id = (select id from mrp_runs where company_id = @companyId order by created_at desc, id desc limit 1)
                  and p.make and p.source_plant_id is null and p.production_order_id is null
                """, new { companyId }, tx)).ToList();
            var steps = new Dictionary<(int, int?), List<(int ItemId, int Seq, string Name, int WcId, decimal Setup, decimal Run, int Machines, int Move)>>();
            foreach (var g in planned.GroupBy(p => p.PlantId))
                foreach (var s in (await conn.QueryAsync<(int ItemId, int Seq, string Name, int WcId, decimal Setup, decimal Run, int Machines, int Move)>($"""
                    select r.item_id, r.seq, r.name, r.work_center_id, r.setup_hours, r.run_hours, r.machines, r.move_days from routing_operations r
                    where r.company_id = @companyId and r.item_id = any(@ids) and {PlantStore.RoutingAt("r", "@plant")} order by r.item_id, r.seq
                    """, new { companyId, ids = g.Select(p => p.ItemId).Distinct().ToArray(), plant = g.Key }, tx)).GroupBy(x => x.ItemId))
                    steps[(s.Key, g.Key)] = [.. s];
            foreach (var p in planned)
            {
                var st = steps.GetValueOrDefault((p.ItemId, p.PlantId)) ?? [];
                if (st.Count == 0) continue;
                var sched = Routing.Schedule(st.Select(x => new ScheduleOp(x.Seq, cals[x.WcId], Routing.Load(x.Setup, x.Run, p.Qty), x.Machines, x.Move)).ToList(),
                    p.RunDate, p.Need);
                foreach (var (x, s) in st.Zip(sched.Ops))
                {
                    if (workCenterId is int w && x.WcId != w) continue;
                    if (s.Start > to) continue;
                    var load = Routing.Load(x.Setup, x.Run, p.Qty);
                    var days = Window(Routing.Spread(new LoadOp(0, cals[x.WcId], x.Machines, s.Start, s.End, load), a, to, out var overdue));
                    if (days.Count == 0) continue;
                    rows.Add(new LoadRow("planned", null, $"MRP #{p.Seq}", null, x.Seq, x.Name, x.WcId, p.ItemCode, p.ItemName, p.Qty, 0, s.Start, s.End, load,
                        sched.Late, overdue, days));
                }
            }
        }
        return (rows, cals);
    }
}
