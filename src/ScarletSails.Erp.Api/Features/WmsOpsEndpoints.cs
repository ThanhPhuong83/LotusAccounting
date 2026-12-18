using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record WmsReplRunInput(int WarehouseId);

/// <summary>
/// Quản lý kho theo việc đợt 3 (309), phần văn phòng: bổ sung ô cố định (tình trạng ô, lập việc, giao người, bỏ, huỷ đã chuyển), đếm trên máy cầm tay (tiến độ, lần quét,
/// cho đếm lại ô), năng suất nhân viên kho theo ngày, bảng điều hành kho (việc chờ, việc trễ theo khu, nhân viên đang làm).
/// </summary>
public static class WmsOpsEndpoints
{
    /// <summary>Mọi thao tác của nhân viên kho trên máy (một dòng mỗi thao tác): nhận, cất, soạn, báo thiếu, đóng thùng, bổ sung, đếm.</summary>
    private const string Activity = """
        select l.worker_id, l.scanned_at as at, 'receive' as kind, l.quantity as q from wms_receipt_lines l join wms_receipts r on r.id = l.receipt_id
        where r.company_id = @companyId and r.warehouse_id = @warehouseId
        union all
        select worker_id, done_at, 'putaway', quantity from wms_tasks where company_id = @companyId and warehouse_id = @warehouseId and status = 'done'
        union all
        select worker_id, done_at, case when status = 'short' then 'short' else 'pick' end, quantity from wms_pick_tasks
        where company_id = @companyId and warehouse_id = @warehouseId and status in ('done', 'short')
        union all
        select pl.worker_id, pl.created_at, 'pack', pl.quantity from wms_package_lines pl join wms_packages k on k.id = pl.package_id join wms_picks p on p.id = k.pick_id
        where p.company_id = @companyId and p.warehouse_id = @warehouseId
        union all
        select worker_id, done_at, case when status = 'short' then 'short' else 'replenish' end, quantity from wms_replenishments
        where company_id = @companyId and warehouse_id = @warehouseId and status in ('done', 'short')
        union all
        select x.worker_id, x.scanned_at, 'count', x.quantity from wms_count_scans x join stocktakes s on s.id = x.stocktake_id
        where x.company_id = @companyId and s.warehouse_id = @warehouseId
        """;

    private static async Task<WmsStore.Wh> WmsWarehouseAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, int companyId, int warehouseId)
    {
        var wh = await WmsStore.WarehouseAsync(conn, tx, companyId, warehouseId);
        if (!wh.Wms) throw new ErpException($"Kho {wh.Code} chưa bật quản lý theo việc.");
        return wh;
    }

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/wms").RequireAuthorization().CompanyScope();

        // ---------------- bổ sung ô cố định
        // Tình trạng ô cố định có mức tối thiểu / tối đa: tồn ô, đang chờ soạn, bổ sung đang mở, tồn dự kiến, dưới mức.
        g.MapGet("/fixed-status", async (HttpContext ctx, Db db, int warehouseId) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await WmsWarehouseAsync(conn, null, companyId, warehouseId);
            var bins = (await WmsStore.BinsAsync(conn, null, companyId, warehouseId)).ToDictionary(b => b.Id);
            var rows = (await conn.QueryAsync("""
                select f.id, f.item_id, i.code as item_code, i.name as item_name, i.unit, f.bin_id, b.code as bin_code, f.min_qty, f.max_qty,
                       coalesce((select sum(quantity) from wms_pick_tasks t where t.from_bin_id = f.bin_id and t.item_id = f.item_id and t.status = 'open'), 0) as picking,
                       coalesce((select sum(quantity) from wms_replenishments r where r.to_bin_id = f.bin_id and r.item_id = f.item_id and r.status = 'open'), 0) as incoming,
                       coalesce((select sum(quantity) from wms_pick_tasks t where t.from_bin_id <> f.bin_id and t.item_id = f.item_id and t.status = 'open'), 0) as other_picking
                from wms_fixed_bins f join items i on i.id = f.item_id join warehouse_bins b on b.id = f.bin_id
                where f.company_id = @companyId and f.warehouse_id = @warehouseId order by b.walk_seq nulls last, b.code, i.code
                """, new { companyId, warehouseId })).Select(r => new Dictionary<string, object?>((IDictionary<string, object?>)r)).ToList();
            foreach (var r in rows)
            {
                var item = (int)r["item_id"]!;
                var stock = bins.TryGetValue((int)r["bin_id"]!, out var b) ? b.Items.GetValueOrDefault(item) : 0;
                var projected = stock - (decimal)r["picking"]! + (decimal)r["incoming"]!;
                r["stock"] = stock;
                r["projected"] = projected;
                r["storage"] = bins.Values.Where(x => x.Id != (int)r["bin_id"]! && Domain.WmsReplenish.SourceZone(x.ZoneKind)).Sum(x => x.Items.GetValueOrDefault(item));
                r["below_min"] = r["min_qty"] is decimal mn && r["max_qty"] is decimal && projected < mn;
            }
            return Results.Ok(rows);
        }).RequirePerm(Perm.VoucherView);

        // Việc bổ sung: đang mở (kiểm tra ô dưới mức trước khi xem) hoặc đã chuyển / thiếu / bỏ trong khoảng ngày.
        g.MapGet("/replenishments", async (HttpContext ctx, Db db, int warehouseId, string? status, DateTime? from, DateTime? to) =>
        {
            var companyId = ctx.CompanyId();
            if (status is not (null or "" or "open" or "done" or "short" or "cancelled")) throw new ErpException("Trạng thái không hợp lệ.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await WmsWarehouseAsync(conn, tx, companyId, warehouseId);
            if (status is null or "" or "open") await WmsReplStore.CheckAsync(conn, tx, companyId, warehouseId);
            var rows = await WmsReplStore.ListAsync(conn, tx, companyId, warehouseId, status, null, from, to);
            await tx.CommitAsync();
            return Results.Ok(rows);
        }).RequirePerm(Perm.VoucherView);

        g.MapPost("/replenishments/run", async (HttpContext ctx, Db db, WmsReplRunInput i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await WmsWarehouseAsync(conn, tx, companyId, i.WarehouseId);
            var before = await conn.ExecuteScalarAsync<int>("select count(*) from wms_replenishments where warehouse_id = @WarehouseId", new { i.WarehouseId }, tx);
            var missing = await WmsReplStore.CheckAsync(conn, tx, companyId, i.WarehouseId);
            var created = await conn.ExecuteScalarAsync<int>("select count(*) from wms_replenishments where warehouse_id = @WarehouseId", new { i.WarehouseId }, tx) - before;
            await tx.CommitAsync();
            return Results.Ok(new { created, missing });
        }).RequirePerm(Perm.VoucherEdit);

        g.MapPut("/replenishments/{id:int}/assign", async (HttpContext ctx, Db db, int id, WmsAssignInput i) =>
        {
            await using var conn = await db.OpenAsync();
            if (i.WorkerId is int w && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from shopfloor_workers where id = @w and company_id = @c and is_active)", new { w, c = ctx.CompanyId() }))
                throw new ErpException("Nhân viên không có hoặc đã nghỉ.");
            if (await conn.ExecuteAsync("update wms_replenishments set assigned_worker_id = @WorkerId where id = @id and company_id = @c and status = 'open'",
                    new { i.WorkerId, id, c = ctx.CompanyId() }) == 0)
                throw new ErpException("Việc không còn đang mở.", 409);
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);

        g.MapPost("/replenishments/{id:int}/cancel", async (HttpContext ctx, Db db, int id, WmsSkipInput i) =>
        {
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await WmsReplStore.CancelAsync(conn, tx, ctx.CompanyId(), ctx.UserId(), id, i.Note);
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);

        g.MapPost("/replenishments/{id:int}/undo", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await WmsReplStore.UndoAsync(conn, tx, ctx.CompanyId(), ctx.UserId(), id);
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);

        // ---------------- đếm trên máy cầm tay
        g.MapGet("/counts", async (HttpContext ctx, Db db, int warehouseId, bool? all) =>
        {
            await using var conn = await db.OpenAsync();
            await WmsWarehouseAsync(conn, null, ctx.CompanyId(), warehouseId);
            return Results.Ok(await WmsCountStore.ListAsync(conn, ctx.CompanyId(), warehouseId, all ?? false));
        }).RequirePerm(Perm.VoucherView);

        g.MapGet("/counts/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from stocktakes where id = @id and company_id = @c and by_bin)", new { id, c = ctx.CompanyId() }))
                throw new ErpException("Không tìm thấy biên bản kiểm kê theo vị trí.", 404);
            return Results.Ok(new { bins = await WmsCountStore.BinsAsync(conn, id), scans = await WmsCountStore.ScansAsync(conn, id, null) });
        }).RequirePerm(Perm.VoucherView);

        g.MapPost("/counts/{id:int}/bins/{binId:int}/recount", async (HttpContext ctx, Db db, int id, int binId) =>
        {
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await WmsCountStore.RecountAsync(conn, tx, ctx.CompanyId(), ctx.UserId(), id, binId);
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);

        // ---------------- năng suất, điều hành
        // Năng suất theo ngày × nhân viên: số thao tác từng loại, số lượng soạn / nhận, giờ đầu / cuối, thời gian làm (từ thao tác đầu đến cuối), thao tác / giờ.
        g.MapGet("/productivity", async (HttpContext ctx, Db db, int warehouseId, DateTime? from, DateTime? to) =>
        {
            var companyId = ctx.CompanyId();
            var toDate = (to ?? WmsStore.Today()).Date;
            var fromDate = (from ?? toDate.AddDays(-6)).Date;
            if (fromDate > toDate) throw new ErpException("Từ ngày sau đến ngày.");
            if ((toDate - fromDate).TotalDays > 366) throw new ErpException("Xem tối đa một năm.");
            await using var conn = await db.OpenAsync();
            await WmsWarehouseAsync(conn, null, companyId, warehouseId);
            return Results.Ok(await conn.QueryAsync($"""
                with a as ({Activity})
                select (a.at at time zone 'Asia/Ho_Chi_Minh')::date as day, a.worker_id, k.code as worker_code, k.name as worker_name, k.team,
                       count(*) filter (where kind = 'receive')::int as receive_lines, coalesce(sum(q) filter (where kind = 'receive'), 0) as receive_qty,
                       count(*) filter (where kind = 'putaway')::int as putaway_tasks,
                       count(*) filter (where kind = 'pick')::int as pick_tasks, coalesce(sum(q) filter (where kind = 'pick'), 0) as pick_qty,
                       count(*) filter (where kind = 'short')::int as short_tasks,
                       count(*) filter (where kind = 'pack')::int as pack_lines,
                       count(*) filter (where kind = 'replenish')::int as replenish_tasks,
                       count(*) filter (where kind = 'count')::int as count_scans,
                       count(*)::int as actions, min(a.at) as first_at, max(a.at) as last_at,
                       round(extract(epoch from max(a.at) - min(a.at)) / 60)::int as span_minutes,
                       case when max(a.at) > min(a.at) then round(count(*) * 3600 / extract(epoch from max(a.at) - min(a.at)), 1) end as per_hour
                from a join shopfloor_workers k on k.id = a.worker_id
                where (a.at at time zone 'Asia/Ho_Chi_Minh')::date between @fromDate and @toDate
                group by 1, 2, 3, 4, 5 order by 1 desc, k.code
                """, new { companyId, warehouseId, fromDate, toDate }));
        }).RequirePerm(Perm.ReportView);

        // Bảng điều hành kho: việc chờ (đồng bộ việc cất, kiểm tra bổ sung trước), việc theo khu, việc chờ quá <lateHours> giờ, phiếu soạn quá ngày giao, nhân viên đang đăng nhập.
        g.MapGet("/board", async (HttpContext ctx, Db db, int warehouseId, int? lateHours) =>
        {
            var companyId = ctx.CompanyId();
            var late = lateHours ?? 4;
            if (late is < 1 or > 168) throw new ErpException("Số giờ tính trễ từ 1 đến 168.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var wh = await WmsWarehouseAsync(conn, tx, companyId, warehouseId);
            await WmsStore.SyncAsync(conn, tx, companyId, warehouseId);
            await WmsReplStore.CheckAsync(conn, tx, companyId, warehouseId);
            var today = WmsStore.Today();
            var p = new { companyId, warehouseId, late, today };
            var summary = await conn.QuerySingleAsync("""
                select (select count(*) from wms_receipts where warehouse_id = @warehouseId and status = 'open')::int as open_receipts,
                       (select count(*) from wms_tasks where warehouse_id = @warehouseId and status = 'open')::int as putaway_open,
                       (select count(*) from wms_tasks where warehouse_id = @warehouseId and status = 'waiting_qc')::int as putaway_qc,
                       (select count(*) from wms_picks where warehouse_id = @warehouseId and status = 'open')::int as picks_open,
                       (select count(*) from wms_picks where warehouse_id = @warehouseId and status = 'picked')::int as picks_ready,
                       (select count(*) from wms_picks where warehouse_id = @warehouseId and status in ('open', 'picked') and due_date < @today::date)::int as picks_late,
                       (select count(*) from wms_pick_tasks where warehouse_id = @warehouseId and status = 'open')::int as pick_tasks,
                       (select count(*) from wms_replenishments where warehouse_id = @warehouseId and status = 'open')::int as replenish_open,
                       (select count(*) from stocktakes where warehouse_id = @warehouseId and by_bin and status = 'draft')::int as counts_open,
                       (select count(*) from wms_logins l join wms_devices d on d.id = l.device_id where d.warehouse_id = @warehouseId and l.logout_at is null)::int as workers_on
                """, p, tx);
            var zones = await conn.QueryAsync("""
                select coalesce(z.code, '') as zone_code, coalesce(z.name, 'Chưa gắn khu / chưa rõ vị trí') as zone_name, t.kind, count(*)::int as tasks,
                       count(*) filter (where t.created_at < now() - make_interval(hours => @late))::int as late
                from (select from_bin_id as bin, 'putaway' as kind, created_at from wms_tasks where warehouse_id = @warehouseId and status = 'open'
                      union all select from_bin_id, 'pick', created_at from wms_pick_tasks where warehouse_id = @warehouseId and status = 'open'
                      union all select from_bin_id, 'replenish', created_at from wms_replenishments where warehouse_id = @warehouseId and status = 'open') t
                left join warehouse_bins b on b.id = t.bin left join wms_zones z on z.id = b.zone_id
                group by 1, 2, 3 order by 1, 3
                """, p, tx);
            var lateRows = await conn.QueryAsync("""
                select * from (
                    select 'putaway' as kind, r.receipt_no as ref_no, i.code as item_code, i.name as item_name, t.quantity, i.unit, fb.code as bin_code, t.created_at, null::date as due_date
                    from wms_tasks t join items i on i.id = t.item_id left join wms_receipts r on r.id = t.receipt_id left join warehouse_bins fb on fb.id = t.from_bin_id
                    where t.warehouse_id = @warehouseId and t.status = 'open' and t.created_at < now() - make_interval(hours => @late)
                    union all
                    select 'pick', p.pick_no, i.code, i.name, t.quantity, i.unit, fb.code, t.created_at, p.due_date
                    from wms_pick_tasks t join wms_picks p on p.id = t.pick_id join items i on i.id = t.item_id left join warehouse_bins fb on fb.id = t.from_bin_id
                    where t.warehouse_id = @warehouseId and t.status = 'open' and (t.created_at < now() - make_interval(hours => @late) or p.due_date < @today::date)
                    union all
                    select 'ship', p.pick_no, null, null, null, null, sb.code, p.created_at, p.due_date
                    from wms_picks p left join warehouse_bins sb on sb.id = p.staging_bin_id
                    where p.warehouse_id = @warehouseId and p.status = 'picked' and p.due_date < @today::date
                    union all
                    select 'replenish', tb.code, i.code, i.name, r.quantity, i.unit, fb.code, r.created_at, null
                    from wms_replenishments r join items i on i.id = r.item_id join warehouse_bins fb on fb.id = r.from_bin_id join warehouse_bins tb on tb.id = r.to_bin_id
                    where r.warehouse_id = @warehouseId and r.status = 'open' and r.created_at < now() - make_interval(hours => @late)) x
                order by due_date nulls last, created_at limit 200
                """, p, tx);
            var workers = await conn.QueryAsync($"""
                with a as ({Activity})
                select k.id as worker_id, k.code as worker_code, k.name as worker_name, d.code as device_code, l.login_at,
                       (select max(at) from a where a.worker_id = k.id) as last_at,
                       (select count(*) from a where a.worker_id = k.id and (a.at at time zone 'Asia/Ho_Chi_Minh')::date = @today::date)::int as actions_today
                from wms_logins l join wms_devices d on d.id = l.device_id join shopfloor_workers k on k.id = l.worker_id
                where d.warehouse_id = @warehouseId and l.logout_at is null order by k.code
                """, p, tx);
            await tx.CommitAsync();
            return Results.Ok(new { warehouse = new { wh.Id, wh.Code, wh.Name }, at = DateTime.UtcNow, late_hours = late, summary, zones, late = lateRows, workers });
        }).RequirePerm(Perm.VoucherView);
    }
}
