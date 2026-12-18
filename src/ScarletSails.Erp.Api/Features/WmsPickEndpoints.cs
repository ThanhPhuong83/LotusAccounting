using System.Globalization;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record WmsWaveInput(int WarehouseId, List<int>? PickIds, string? Note, int? WorkerId);

/// <summary>
/// Soạn hàng của kho theo việc (308), phần văn phòng: nguồn cần soạn (đơn bán theo ngày giao, lệnh điều chuyển, lệnh sản xuất, lời gọi vật tư của trạm), lập phiếu soạn,
/// gom đợt soạn, giao người, huỷ việc đã lấy / phiếu, xác nhận giao, in phiếu đóng gói và nhãn thùng.
/// </summary>
public static class WmsPickEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/wms").RequireAuthorization().CompanyScope();

        // ---------------- nguồn cần soạn
        g.MapGet("/pick-sources", async (HttpContext ctx, Db db, int warehouseId) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var wh = await WmsPickStore.WarehouseAsync(conn, tx, companyId, warehouseId);
            var sales = new List<object>();
            foreach (var o in await conn.QueryAsync<(int Id, string No, DateTime Date, DateTime? Delivery, string Partner, decimal Remaining, int Lines)>("""
                    select o.id, o.order_no, o.order_date::timestamp, o.delivery_date::timestamp, p.name,
                           sum(greatest(0, ol.quantity - coalesce(x.q, 0) - coalesce(r.q, 0))), count(*) filter (where ol.quantity > coalesce(x.q, 0) + coalesce(r.q, 0))::int
                    from orders o join order_lines ol on ol.order_id = o.id join items i on i.id = ol.item_id join partners p on p.id = o.partner_id
                    left join lateral (select sum(trade_order_qty(v.voucher_type, t.quantity)) as q from trade_lines t join vouchers v on v.id = t.voucher_id
                                       where t.order_line_id = ol.id and t.delivery_line_id is null and v.status = 'posted') x on true
                    left join lateral (select sum(case when pk.status in ('open', 'picked') then pl.quantity - pl.short_qty
                                                       else (select coalesce(sum(t.quantity), 0) from wms_pick_tasks t where t.pick_line_id = pl.id and t.status = 'done') end) as q
                                       from wms_pick_lines pl join wms_picks pk on pk.id = pl.pick_id
                                       where pl.order_line_id = ol.id and (pk.status in ('open', 'picked')
                                             or (pk.status = 'shipped' and exists(select 1 from vouchers v where v.id = pk.voucher_id and v.status <> 'posted')))) r on true
                    where o.company_id = @companyId and o.kind = 'SO' and o.status = 'open' and i.item_type <> 'service' and (ol.warehouse_id is null or ol.warehouse_id = @warehouseId)
                    group by o.id, o.order_no, o.order_date, o.delivery_date, p.name
                    having sum(greatest(0, ol.quantity - coalesce(x.q, 0) - coalesce(r.q, 0))) > 0
                    order by o.delivery_date nulls last, o.order_no limit 200
                    """, new { companyId, warehouseId }, tx))
                sales.Add(new { id = o.Id, no = o.No, date = o.Date, due_date = o.Delivery, partner_name = o.Partner, remaining = o.Remaining, lines = o.Lines,
                    blocked = await ApprovalEndpoints.BlockingRuleAsync(conn, tx, companyId, orderId: o.Id) });
            var transfers = new List<object>();
            foreach (var t in await conn.QueryAsync<(int Id, string No, DateTime Ship, string To)>("""
                    select t.id, t.transfer_no, t.ship_date::timestamp, w.code || ' ' || w.name from plant_transfers t join warehouses w on w.id = t.to_warehouse_id
                    where t.company_id = @companyId and t.from_warehouse_id = @warehouseId and t.status = 'open' order by t.ship_date, t.transfer_no limit 100
                    """, new { companyId, warehouseId }, tx))
            {
                var src = await WmsPickStore.SourceLinesAsync(conn, tx, companyId, "transfer", t.Id, warehouseId);
                if (src.Sum(s => s.Remaining) > 0)
                    transfers.Add(new { id = t.Id, no = t.No, due_date = t.Ship, partner_name = $"Đến {t.To}", remaining = src.Sum(s => s.Remaining), lines = src.Count(s => s.Remaining > 0) });
            }
            var production = new List<object>();
            foreach (var p in await conn.QueryAsync<(int Id, string Code, DateTime? Due, string? Desc)>("""
                    select id, code, due_date::timestamp, description from production_orders where company_id = @companyId and warehouse_id = @warehouseId and status = 'open'
                    order by due_date nulls last, code limit 100
                    """, new { companyId, warehouseId }, tx))
            {
                var src = await WmsPickStore.SourceLinesAsync(conn, tx, companyId, "production", p.Id, warehouseId);
                if (src.Sum(s => s.Remaining) > 0)
                    production.Add(new { id = p.Id, no = p.Code, due_date = p.Due, partner_name = p.Desc, remaining = src.Sum(s => s.Remaining), lines = src.Count(s => s.Remaining > 0) });
            }
            // Lời gọi vật tư của trạm: lệnh đang chạy ở trạm (nếu có) để soạn cấp vật tư.
            var andon = await conn.QueryAsync("""
                select a.id, a.called_at, a.accepted_at, a.note, s.code as station_code, s.name as station_name, k.name as worker_name, ro.id as production_order_id, ro.code as production_order_code,
                       (select p.pick_no from wms_picks p where p.andon_id = a.id and p.status <> 'cancelled' order by p.id desc limit 1) as pick_no
                from shopfloor_andon a join shopfloor_stations s on s.id = a.station_id left join shopfloor_workers k on k.id = a.worker_id
                left join lateral (select po.id, po.code, po.warehouse_id from shopfloor_runs r join production_order_operations op on op.id = r.operation_id
                                   join production_orders po on po.id = op.order_id where r.station_id = a.station_id and r.status in ('running', 'paused') order by r.started_at desc limit 1) ro on true
                where a.company_id = @companyId and a.kind = 'material' and a.done_at is null and (ro.warehouse_id is null or ro.warehouse_id = @warehouseId)
                order by a.called_at
                """, new { companyId, warehouseId }, tx);
            await tx.CommitAsync();
            return Results.Ok(new { warehouse = new { id = wh.Id, code = wh.Code, wms = wh.Wms, shipping_bin_id = wh.ShippingBinId, ship_doc = wh.ShipDoc }, sales, transfers, production, andon });
        }).RequirePerm(Perm.VoucherView);

        g.MapGet("/pick-sources/lines", async (HttpContext ctx, Db db, int warehouseId, string kind, int sourceId) =>
        {
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var rows = await WmsPickStore.SourceLinesAsync(conn, tx, ctx.CompanyId(), kind, sourceId, warehouseId);
            await tx.CommitAsync();
            return Results.Ok(rows.Select(s => new { key = s.Key, order_line_id = s.OrderLineId, item_id = s.ItemId, item_code = s.ItemCode, item_name = s.ItemName, unit = s.Unit,
                ordered = s.Ordered, done = s.Done, reserved = s.Reserved, remaining = s.Remaining }));
        }).RequirePerm(Perm.VoucherView);

        // ---------------- phiếu soạn
        g.MapPost("/picks", async (HttpContext ctx, Db db, WmsPickInput i) =>
        {
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var (id, no) = await WmsPickStore.CreateAsync(conn, tx, ctx.CompanyId(), ctx.UserId(), i);
            await tx.CommitAsync();
            return Results.Ok(new { id, pick_no = no });
        }).RequirePerm(Perm.VoucherEdit);

        g.MapGet("/picks", async (HttpContext ctx, Db db, int? warehouseId, string? status, DateTime? from, DateTime? to) =>
        {
            var toDate = (to ?? DateTime.Today).Date;
            var fromDate = (from ?? toDate.AddDays(-30)).Date;
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync(WmsPickStore.PickListSql + """
                 where p.company_id = @c and (@warehouseId::int is null or p.warehouse_id = @warehouseId)
                   and (p.status in ('open', 'picked') or (p.created_at at time zone 'Asia/Ho_Chi_Minh')::date between @fromDate and @toDate)
                   and (@status::text is null or p.status = @status)
                 order by case when p.status in ('open', 'picked') then 0 else 1 end, p.due_date nulls last, p.created_at desc limit 2000
                """, new { c = ctx.CompanyId(), warehouseId, status = string.IsNullOrWhiteSpace(status) ? null : status, fromDate, toDate }));
        }).RequirePerm(Perm.VoucherView);

        g.MapGet("/picks/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await WmsPickStore.DetailAsync(conn, null, ctx.CompanyId(), id));
        }).RequirePerm(Perm.VoucherView);

        g.MapPut("/picks/{id:int}/assign", async (HttpContext ctx, Db db, int id, WmsAssignInput i) =>
        {
            await using var conn = await db.OpenAsync();
            if (i.WorkerId is int w && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from shopfloor_workers where id = @w and company_id = @c and is_active)", new { w, c = ctx.CompanyId() }))
                throw new ErpException("Nhân viên không có hoặc đã nghỉ.");
            if (await conn.ExecuteAsync("update wms_picks set assigned_worker_id = @WorkerId where id = @id and company_id = @c and status in ('open', 'picked')", new { i.WorkerId, id, c = ctx.CompanyId() }) == 0)
                throw new ErpException("Phiếu soạn không còn đang soạn.", 409);
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);

        g.MapPost("/picks/{id:int}/cancel", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await WmsPickStore.CancelAsync(conn, tx, ctx.CompanyId(), ctx.UserId(), id);
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);

        g.MapPost("/picks/{id:int}/ship", async (HttpContext ctx, Db db, TradeService trades, int id) =>
        {
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var r = await WmsPickStore.ShipAsync(conn, tx, trades, ctx.CompanyId(), ctx.UserId(), id, ctx.User.HasPerm(Perm.VoucherPost), null);
            await tx.CommitAsync();
            return Results.Ok(r);
        }).RequirePerm(Perm.VoucherEdit);

        // Chứng từ của phiếu đã giao bị xoá (văn phòng xoá hoá đơn nháp / phiếu): phiếu về "soạn xong" để giao lại hoặc huỷ việc đã lấy.
        g.MapPost("/picks/{id:int}/reopen", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            if (await conn.ExecuteAsync("""
                    update wms_picks set status = 'picked', shipped_at = null, post_error = null, ship_client_id = null
                    where id = @id and company_id = @c and status = 'shipped' and voucher_id is null
                    """, new { id, c = ctx.CompanyId() }) == 0)
                throw new ErpException("Chỉ mở lại phiếu đã giao mà chứng từ xuất đã bị xoá.", 409);
            await Audit.WriteAsync(conn, null, ctx.CompanyId(), ctx.UserId(), "reopen", "wms_picks", id, "Mở lại phiếu soạn (chứng từ xuất đã xoá)");
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);

        g.MapPost("/pick-tasks/{id:int}/undo", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await WmsPickStore.UndoTaskAsync(conn, tx, ctx.CompanyId(), ctx.UserId(), id);
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);

        // ---------------- đợt soạn
        g.MapGet("/waves", async (HttpContext ctx, Db db, int? warehouseId, DateTime? from, DateTime? to) =>
        {
            var toDate = (to ?? DateTime.Today).Date;
            var fromDate = (from ?? toDate.AddDays(-30)).Date;
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select w.id, w.wave_no, w.status, w.note, w.created_at, w.warehouse_id, wh.code as warehouse_code, w.assigned_worker_id, k.name as assigned_worker_name,
                       (select count(*) from wms_picks p where p.wave_id = w.id)::int as picks,
                       (select string_agg(p.pick_no, ', ' order by p.pick_no) from wms_picks p where p.wave_id = w.id) as pick_nos,
                       (select count(*) from wms_pick_tasks t join wms_picks p on p.id = t.pick_id where p.wave_id = w.id and t.status = 'open')::int as open_tasks
                from wms_waves w join warehouses wh on wh.id = w.warehouse_id left join shopfloor_workers k on k.id = w.assigned_worker_id
                where w.company_id = @c and (@warehouseId::int is null or w.warehouse_id = @warehouseId)
                  and (w.status = 'open' or (w.created_at at time zone 'Asia/Ho_Chi_Minh')::date between @fromDate and @toDate)
                order by case when w.status = 'open' then 0 else 1 end, w.created_at desc limit 500
                """, new { c = ctx.CompanyId(), warehouseId, fromDate, toDate }));
        }).RequirePerm(Perm.VoucherView);

        g.MapPost("/waves", async (HttpContext ctx, Db db, WmsWaveInput i) =>
        {
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var (id, no) = await WmsPickStore.CreateWaveAsync(conn, tx, ctx.CompanyId(), ctx.UserId(), i.WarehouseId, [.. i.PickIds ?? []], i.Note, i.WorkerId);
            await tx.CommitAsync();
            return Results.Ok(new { id, wave_no = no });
        }).RequirePerm(Perm.VoucherEdit);

        // Bỏ đợt: các phiếu soạn trở lại riêng lẻ (không đổi việc đã lấy).
        g.MapPost("/waves/{id:int}/cancel", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            if (await conn.ExecuteAsync("update wms_waves set status = 'cancelled' where id = @id and company_id = @c and status = 'open'", new { id, c = ctx.CompanyId() }, tx) == 0)
                throw new ErpException("Đợt soạn không còn mở.", 409);
            await conn.ExecuteAsync("update wms_picks set wave_id = null where wave_id = @id and status in ('open', 'picked')", new { id }, tx);
            await Audit.WriteAsync(conn, tx, ctx.CompanyId(), ctx.UserId(), "cancel", "wms_waves", id, "Bỏ đợt soạn");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);

        // ---------------- in
        g.MapGet("/picks/{id:int}/packing.pdf", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var p = await PrintHeadAsync(conn, companyId, id);
            var company = await conn.QuerySingleAsync<PrintCompany>("""
                select name as "Name", address as "Address", tax_code as "TaxCode", director as "Director", chief_accountant as "ChiefAccountant", cashier as "Cashier" from companies where id = @companyId
                """, new { companyId });
            var packed = (await conn.QueryAsync<(int Package, string Code, string Name, string Unit, string? Lot, decimal Qty)>("""
                select k.package_no, i.code, i.name, i.unit, l.lot_no, sum(l.quantity) from wms_package_lines l join wms_packages k on k.id = l.package_id join items i on i.id = l.item_id
                where k.pick_id = @id group by 1, 2, 3, 4, 5 order by 1, 2, 5
                """, new { id })).ToList();
            var picked = (await conn.QueryAsync<(string Code, string Name, string Unit, string? Lot, decimal Qty)>("""
                select i.code, i.name, i.unit, t.lot_no, sum(t.quantity) from wms_pick_tasks t join items i on i.id = t.item_id where t.pick_id = @id and t.status = 'done'
                group by 1, 2, 3, 4 order by 1, 4
                """, new { id })).ToList();
            var loose = picked.Select(x => (x.Code, x.Name, x.Unit, x.Lot,
                    Qty: x.Qty - packed.Where(k => k.Code == x.Code && string.Equals(k.Lot, x.Lot, StringComparison.OrdinalIgnoreCase)).Sum(k => k.Qty)))
                .Where(x => x.Qty > 0).ToList();
            var packages = await conn.ExecuteScalarAsync<int>("select count(*) from wms_packages where pick_id = @id", new { id });
            return Results.File(VoucherPrint.WmsPacking(company, p, packages, packed, loose), Pdf.ContentType, $"DongGoi-{p.No}.pdf");
        }).RequirePerm(Perm.VoucherView);

        g.MapGet("/picks/{id:int}/box-labels.pdf", async (HttpContext ctx, Db db, int id, string? format) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var p = await PrintHeadAsync(conn, companyId, id);
            var boxes = (await conn.QueryAsync<(int No, int Lines, decimal Qty)>("""
                select k.package_no, count(distinct l.item_id)::int, coalesce(sum(l.quantity), 0) from wms_packages k left join wms_package_lines l on l.package_id = k.id
                where k.pick_id = @id group by k.package_no order by k.package_no
                """, new { id })).ToList();
            if (boxes.Count == 0) throw new ErpException("Phiếu soạn chưa có thùng nào.");
            using var gen = new QRCoder.QRCodeGenerator();
            var vi = CultureInfo.GetCultureInfo("vi-VN");
            var labels = boxes.Select(b =>
            {
                var text = $"BOX:{p.No}-{b.No}";
                using var d = gen.CreateQrCode(text, QRCoder.QRCodeGenerator.ECCLevel.M);
                return new WmsLabel($"{p.No} · thùng {b.No}/{boxes.Count}", p.Destination,
                    $"{p.Source} · {b.Lines} mặt hàng, {b.Qty.ToString("#,0.###", vi)}{(p.Address is null ? "" : $" · {p.Address}")}", new QRCoder.PngByteQRCode(d).GetGraphic(8), false, text);
            }).ToList();
            return Results.File(VoucherPrint.WmsLabels(labels, format == "roll"), Pdf.ContentType, $"NhanThung-{p.No}.pdf");
        }).RequirePerm(Perm.VoucherView);
    }

    private static async Task<WmsPackingHead> PrintHeadAsync(NpgsqlConnection conn, int companyId, int id)
        => await conn.QuerySingleOrDefaultAsync<WmsPackingHead>("""
            select p.pick_no as "No", coalesce(pa.name, 'Kho ' || tw.code || ' ' || tw.name, 'Lệnh sản xuất ' || po.code) as "Destination",
                   coalesce('Đơn ' || o.order_no, 'Điều chuyển ' || pt.transfer_no, 'Lệnh ' || po.code) as "Source", coalesce(pa.address, tw.address) as "Address",
                   coalesce(p.shipped_at, now())::timestamp as "Date", v.voucher_no as "VoucherNo"
            from wms_picks p left join orders o on o.id = p.order_id left join partners pa on pa.id = o.partner_id
            left join plant_transfers pt on pt.id = p.plant_transfer_id left join warehouses tw on tw.id = pt.to_warehouse_id
            left join production_orders po on po.id = p.production_order_id left join vouchers v on v.id = p.voucher_id
            where p.id = @id and p.company_id = @companyId
            """, new { id, companyId }) ?? throw new ErpException("Không tìm thấy phiếu soạn.", 404);
}
