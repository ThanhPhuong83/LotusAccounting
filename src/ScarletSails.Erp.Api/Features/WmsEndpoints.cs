using System.Globalization;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <param name="ShippingBinId">Vị trí chờ giao (308): hàng soạn xong chuyển vào đây, chứng từ xuất lấy từ đây.</param>
/// <param name="LineBinId">Vị trí cấp ra chuyền (vật tư soạn cho lệnh sản xuất); trống = vị trí chờ giao.</param>
/// <param name="ShipDoc">Chứng từ khi giao đơn bán: invoice hoá đơn bán nháp, delivery phiếu xuất giao hàng.</param>
public sealed record WmsWarehouseInput(bool Wms, int? ReceivingBinId, string? PutawayRules, int? ShippingBinId = null, int? LineBinId = null, string? ShipDoc = null);
public sealed record WmsZoneInput(int WarehouseId, string? Code, string? Name, string? Kind);
public sealed record WmsBinLayoutRow(int Id, int? ZoneId, int? WalkSeq);
public sealed record WmsBinLayoutInput(int WarehouseId, List<WmsBinLayoutRow>? Bins);
public sealed record WmsFixedBinInput(int WarehouseId, int ItemId, int BinId, decimal? MinQty, decimal? MaxQty);
public sealed record WmsDeviceInput(string? Code, string? Name, int WarehouseId, bool IsActive = true);
public sealed record WmsAssignInput(int? WorkerId);
public sealed record WmsSkipInput(string? Note);

/// <summary>
/// Quản lý kho theo việc (307), phần văn phòng: bật cho từng kho (vị trí nhận hàng, thứ tự quy tắc gợi ý cất), khu trong kho, gắn vị trí vào khu và thứ tự đi,
/// ô cố định của mặt hàng, máy cầm tay (cấp mã máy), nhân viên kho, phiếu nhận hàng, việc cất hàng (giao người, bỏ, huỷ cất), in nhãn vị trí / mặt hàng / lô.
/// </summary>
public static class WmsEndpoints
{
    private static string? Clean(string? s, int max, string label)
    {
        s = string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        return s?.Length > max ? throw new ErpException($"{label} tối đa {max} ký tự.") : s;
    }

    private static async Task EnsureWarehouseAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, int companyId, int warehouseId)
    {
        if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from warehouses where id = @warehouseId and company_id = @companyId)", new { warehouseId, companyId }, tx))
            throw new ErpException("Kho không thuộc đơn vị đang làm việc.", 404);
    }

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/wms").RequireAuthorization().CompanyScope();

        // ---------------- kho
        g.MapGet("/warehouses", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select w.id, w.code, w.name, w.wms, w.wms_receiving_bin_id as receiving_bin_id, b.code as receiving_bin_code, w.wms_putaway_rules as putaway_rules,
                       w.wms_shipping_bin_id as shipping_bin_id, sb.code as shipping_bin_code, w.wms_line_bin_id as line_bin_id, lb.code as line_bin_code, w.wms_ship_doc as ship_doc,
                       (select count(*) from wms_picks p where p.warehouse_id = w.id and p.status in ('open', 'picked'))::int as open_picks,
                       (select count(*) from warehouse_bins x where x.warehouse_id = w.id and x.is_active)::int as bins,
                       (select count(*) from wms_zones z where z.warehouse_id = w.id)::int as zones,
                       (select count(*) from wms_receipts r where r.warehouse_id = w.id and r.status = 'open')::int as open_receipts,
                       (select count(*) from wms_tasks t where t.warehouse_id = w.id and t.status in ('open', 'waiting_qc'))::int as open_tasks
                from warehouses w left join warehouse_bins b on b.id = w.wms_receiving_bin_id left join warehouse_bins sb on sb.id = w.wms_shipping_bin_id
                left join warehouse_bins lb on lb.id = w.wms_line_bin_id where w.company_id = @c order by w.code
                """, new { c = ctx.CompanyId() }));
        }).RequirePerm(Perm.VoucherView);

        g.MapPut("/warehouses/{id:int}", async (HttpContext ctx, Db db, int id, WmsWarehouseInput i) =>
        {
            var companyId = ctx.CompanyId();
            var rules = WmsRules.NormalizeRules(i.PutawayRules ?? "fixed,same,empty");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var wh = await WmsStore.WarehouseAsync(conn, tx, companyId, id);
            var pw = await WmsPickStore.WarehouseAsync(conn, tx, companyId, id);
            if (i.Wms)
            {
                if (i.ReceivingBinId is not int rb) throw new ErpException("Chọn vị trí nhận hàng của kho (hàng nhận bằng máy cầm tay để ở đây chờ cất).");
                var bin = await conn.QuerySingleOrDefaultAsync<(int Wh, bool Active, string? Kind, string Code)>(
                    "select b.warehouse_id, b.is_active, z.kind, b.code from warehouse_bins b left join wms_zones z on z.id = b.zone_id where b.id = @rb and b.company_id = @companyId", new { rb, companyId }, tx);
                if (bin.Wh != id) throw new ErpException("Vị trí nhận hàng phải thuộc kho này.");
                if (!bin.Active) throw new ErpException($"Vị trí {bin.Code} đã ngừng dùng.");
                if (bin.Kind is not (null or "receiving")) throw new ErpException($"Vị trí {bin.Code} thuộc khu {WmsRules.ZoneKinds[bin.Kind].ToLowerInvariant()} — vị trí nhận hàng phải ở khu nhận hàng (hoặc chưa gắn khu).");
                foreach (var (sid, label) in new[] { (i.ShippingBinId, "Vị trí chờ giao"), (i.LineBinId, "Vị trí cấp ra chuyền") })
                {
                    if (sid is not int x) continue;
                    if (x == rb) throw new ErpException($"{label} phải khác vị trí nhận hàng.");
                    var sb = await conn.QuerySingleOrDefaultAsync<(int Wh, bool Active, string? Kind, string Code)>(
                        "select b.warehouse_id, b.is_active, z.kind, b.code from warehouse_bins b left join wms_zones z on z.id = b.zone_id where b.id = @x and b.company_id = @companyId", new { x, companyId }, tx);
                    if (sb.Wh != id) throw new ErpException($"{label} phải thuộc kho này.");
                    if (!sb.Active) throw new ErpException($"Vị trí {sb.Code} đã ngừng dùng.");
                    if (sb.Kind is not (null or "shipping")) throw new ErpException($"{label} {sb.Code} thuộc khu {WmsRules.ZoneKinds[sb.Kind].ToLowerInvariant()} — chọn vị trí ở khu giao hàng (hoặc chưa gắn khu).");
                }
            }
            if (i.ShipDoc is not (null or "invoice" or "delivery")) throw new ErpException("Chứng từ khi giao đơn bán: hoá đơn bán hoặc phiếu giao hàng.");
            else if (wh.Wms && await conn.ExecuteScalarAsync<bool>("""
                    select exists(select 1 from wms_receipts where warehouse_id = @id and status = 'open') or exists(select 1 from wms_tasks where warehouse_id = @id and status in ('open', 'waiting_qc'))
                        or exists(select 1 from wms_picks where warehouse_id = @id and status in ('open', 'picked'))
                    """, new { id }, tx))
                throw new ErpException("Kho còn phiếu nhận đang mở, việc cất chưa xong hoặc phiếu soạn chưa giao. Xử lý xong rồi mới tắt.", 409);
            if (i.Wms && (i.ShippingBinId != pw.ShippingBinId || i.LineBinId != pw.LineBinId)
                && await conn.ExecuteScalarAsync<bool>("select exists(select 1 from wms_picks where warehouse_id = @id and status in ('open', 'picked'))", new { id }, tx))
                throw new ErpException("Kho còn phiếu soạn chưa giao — giao hoặc huỷ xong rồi mới đổi vị trí chờ giao / cấp ra chuyền.", 409);
            await conn.ExecuteAsync("""
                update warehouses set wms = @Wms, wms_receiving_bin_id = @ReceivingBinId, wms_putaway_rules = @rules, wms_shipping_bin_id = @ShippingBinId, wms_line_bin_id = @LineBinId,
                       wms_ship_doc = coalesce(@ShipDoc, wms_ship_doc) where id = @id
                """, new { i.Wms, i.ReceivingBinId, rules, i.ShippingBinId, i.LineBinId, i.ShipDoc, id }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "update", "warehouses", id,
                $"Quản lý kho theo việc {wh.Code}: {(i.Wms ? "bật" : "tắt")}; gợi ý cất: {string.Join(" → ", rules.Split(',').Select(r => WmsRules.RuleNames[r]))}");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.CatEdit);

        // ---------------- khu
        g.MapGet("/zones", async (HttpContext ctx, Db db, int warehouseId) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select z.id, z.code, z.name, z.kind, (select count(*) from warehouse_bins b where b.zone_id = z.id)::int as bins
                from wms_zones z where z.company_id = @c and z.warehouse_id = @warehouseId order by z.code
                """, new { c = ctx.CompanyId(), warehouseId }));
        }).RequirePerm(Perm.VoucherView);
        g.MapPost("/zones", (HttpContext ctx, Db db, WmsZoneInput i) => SaveZoneAsync(ctx, db, null, i)).RequirePerm(Perm.CatEdit);
        g.MapPut("/zones/{id:int}", (HttpContext ctx, Db db, int id, WmsZoneInput i) => SaveZoneAsync(ctx, db, id, i)).RequirePerm(Perm.CatEdit);
        g.MapDelete("/zones/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            if (await conn.ExecuteAsync("delete from wms_zones where id = @id and company_id = @c", new { id, c = ctx.CompanyId() }) == 0) throw new ErpException("Không tìm thấy khu.", 404);
            return Results.Ok();
        }).RequirePerm(Perm.CatEdit);

        // ---------------- vị trí: khu, thứ tự đi
        g.MapGet("/bins", async (HttpContext ctx, Db db, int warehouseId) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await EnsureWarehouseAsync(conn, null, companyId, warehouseId);
            var bins = (await WmsStore.BinsAsync(conn, null, companyId, warehouseId)).ToDictionary(b => b.Id);
            var rows = await conn.QueryAsync<(int Id, string Code, string? Name, bool Active, int? ZoneId, int? Seq, decimal? Cap)>("""
                select id, code, name, is_active, zone_id, walk_seq, capacity from warehouse_bins where company_id = @companyId and warehouse_id = @warehouseId order by walk_seq nulls last, code
                """, new { companyId, warehouseId });
            return Results.Ok(rows.Select(r => new { id = r.Id, code = r.Code, name = r.Name, is_active = r.Active, zone_id = r.ZoneId, walk_seq = r.Seq, capacity = r.Cap,
                stock = bins.TryGetValue(r.Id, out var b) ? b.Total : 0, items = bins.TryGetValue(r.Id, out var b2) ? b2.Items.Count(x => x.Value != 0) : 0 }));
        }).RequirePerm(Perm.VoucherView);

        g.MapPut("/bins", async (HttpContext ctx, Db db, WmsBinLayoutInput i) =>
        {
            var companyId = ctx.CompanyId();
            var rows = i.Bins ?? [];
            if (rows.Any(r => r.WalkSeq is < 0 or > 999_999)) throw new ErpException("Thứ tự đi từ 0 đến 999.999.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await EnsureWarehouseAsync(conn, tx, companyId, i.WarehouseId);
            var zoneIds = rows.Select(r => r.ZoneId).OfType<int>().Distinct().ToArray();
            if (await conn.ExecuteScalarAsync<int>("select count(*) from wms_zones where id = any(@zoneIds) and warehouse_id = @WarehouseId", new { zoneIds, i.WarehouseId }, tx) != zoneIds.Length)
                throw new ErpException("Khu phải thuộc kho đang chọn.");
            var recv = await conn.ExecuteScalarAsync<int?>("select wms_receiving_bin_id from warehouses where id = @WarehouseId", new { i.WarehouseId }, tx);
            foreach (var r in rows)
            {
                if (await conn.ExecuteAsync("update warehouse_bins set zone_id = @ZoneId, walk_seq = @WalkSeq where id = @Id and warehouse_id = @WarehouseId and company_id = @companyId",
                        new { r.ZoneId, r.WalkSeq, r.Id, i.WarehouseId, companyId }, tx) == 0)
                    throw new ErpException("Vị trí không thuộc kho đang chọn.");
            }
            if (recv is int rb && await conn.ExecuteScalarAsync<string?>("select z.kind from warehouse_bins b join wms_zones z on z.id = b.zone_id where b.id = @rb", new { rb }, tx) is { } k && k != "receiving")
                throw new ErpException("Vị trí nhận hàng của kho phải ở khu nhận hàng (hoặc chưa gắn khu).");
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "update", "warehouse_bins", i.WarehouseId, $"Khu, thứ tự đi của {rows.Count} vị trí");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.CatEdit);

        // ---------------- ô cố định của mặt hàng
        g.MapGet("/fixed-bins", async (HttpContext ctx, Db db, int warehouseId) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select f.id, f.item_id, i.code as item_code, i.name as item_name, i.unit, f.bin_id, b.code as bin_code, f.min_qty, f.max_qty
                from wms_fixed_bins f join items i on i.id = f.item_id join warehouse_bins b on b.id = f.bin_id
                where f.company_id = @c and f.warehouse_id = @warehouseId order by b.code, i.code
                """, new { c = ctx.CompanyId(), warehouseId }));
        }).RequirePerm(Perm.VoucherView);

        g.MapPut("/fixed-bins", async (HttpContext ctx, Db db, WmsFixedBinInput i) =>
        {
            var companyId = ctx.CompanyId();
            if (i.MinQty is < 0 || i.MaxQty is <= 0 || i.MinQty is decimal mn && i.MaxQty is decimal mx && mn > mx) throw new ErpException("Mức tối thiểu ≥ 0, tối đa > 0, tối thiểu không quá tối đa.");
            await using var conn = await db.OpenAsync();
            await EnsureWarehouseAsync(conn, null, companyId, i.WarehouseId);
            var bin = await conn.QuerySingleOrDefaultAsync<(int Wh, string? Kind, string Code)>(
                "select b.warehouse_id, z.kind, b.code from warehouse_bins b left join wms_zones z on z.id = b.zone_id where b.id = @BinId and b.company_id = @companyId", new { i.BinId, companyId });
            if (bin.Wh != i.WarehouseId) throw new ErpException("Vị trí phải thuộc kho đang chọn.");
            if (!WmsRules.PutawayZone(bin.Kind)) throw new ErpException($"Ô cố định phải ở khu cất trữ hoặc soạn lẻ (vị trí {bin.Code} thuộc khu {WmsRules.ZoneKinds[bin.Kind!].ToLowerInvariant()}).");
            if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from items where id = @ItemId and company_id = @companyId and item_type <> 'service')", new { i.ItemId, companyId }))
                throw new ErpException("Mặt hàng phải là hàng tồn kho của đơn vị.");
            var id = await conn.ExecuteScalarAsync<int>("""
                insert into wms_fixed_bins(company_id, warehouse_id, item_id, bin_id, min_qty, max_qty) values (@companyId, @WarehouseId, @ItemId, @BinId, @MinQty, @MaxQty)
                on conflict (warehouse_id, item_id) do update set bin_id = excluded.bin_id, min_qty = excluded.min_qty, max_qty = excluded.max_qty returning id
                """, new { companyId, i.WarehouseId, i.ItemId, i.BinId, i.MinQty, i.MaxQty });
            return Results.Ok(new { id });
        }).RequirePerm(Perm.CatEdit);

        g.MapDelete("/fixed-bins/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            if (await conn.ExecuteAsync("delete from wms_fixed_bins where id = @id and company_id = @c", new { id, c = ctx.CompanyId() }) == 0) throw new ErpException("Không tìm thấy ô cố định.", 404);
            return Results.Ok();
        }).RequirePerm(Perm.CatEdit);

        // ---------------- máy cầm tay
        g.MapGet("/devices", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select d.id, d.code, d.name, d.warehouse_id, w.code as warehouse_code, d.token_hint, d.is_active, d.last_seen,
                       (select k.name from wms_logins l join shopfloor_workers k on k.id = l.worker_id where l.device_id = d.id and l.logout_at is null) as worker_name
                from wms_devices d join warehouses w on w.id = d.warehouse_id where d.company_id = @c order by d.code
                """, new { c = ctx.CompanyId() }));
        }).RequirePerm(Perm.VoucherView);
        g.MapPost("/devices", (HttpContext ctx, Db db, WmsDeviceInput i) => SaveDeviceAsync(ctx, db, null, i)).RequirePerm(Perm.SysAdmin);
        g.MapPut("/devices/{id:int}", (HttpContext ctx, Db db, int id, WmsDeviceInput i) => SaveDeviceAsync(ctx, db, id, i)).RequirePerm(Perm.SysAdmin);
        g.MapPost("/devices/{id:int}/token", async (HttpContext ctx, Db db, int id) =>
        {
            var token = ShopfloorStore.NewToken();
            await using var conn = await db.OpenAsync();
            if (await conn.ExecuteAsync("update wms_devices set token_hash = @h, token_hint = @hint where id = @id and company_id = @c", new { h = ShopfloorStore.HashToken(token), hint = token[..6], id, c = ctx.CompanyId() }) == 0)
                throw new ErpException("Không tìm thấy máy.", 404);
            await conn.ExecuteAsync("update wms_logins set logout_at = now() where device_id = @id and logout_at is null", new { id });
            await Audit.WriteAsync(conn, null, ctx.CompanyId(), ctx.UserId(), "token", "wms_devices", id, "Cấp lại mã máy cầm tay");
            return Results.Ok(new { token });
        }).RequirePerm(Perm.SysAdmin);
        g.MapDelete("/devices/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            await OwnRecord.EnsureAsync(conn, null, "wms_devices", id, ctx.CompanyId(), "Không tìm thấy máy.");
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from wms_receipts where device_id = @id) or exists(select 1 from wms_logins where device_id = @id)", new { id }))
                throw new ErpException("Máy đã có số liệu. Bỏ chọn Đang dùng thay vì xoá.", 409);
            if (await conn.ExecuteAsync("delete from wms_devices where id = @id and company_id = @c", new { id, c = ctx.CompanyId() }) == 0) throw new ErpException("Không tìm thấy máy.", 404);
            return Results.Ok();
        }).RequirePerm(Perm.SysAdmin);

        // ---------------- nhân viên kho (dùng chung danh mục công nhân của điều hành xưởng)
        g.MapGet("/workers", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select k.id, k.code, k.name, k.team, k.is_active, k.is_leader, k.badge_no, k.pin_hash is not null as has_pin, k.locked_until > now() as locked,
                       (select d.code from wms_logins l join wms_devices d on d.id = l.device_id where l.worker_id = k.id and l.logout_at is null) as device_code
                from shopfloor_workers k where k.company_id = @c order by k.code
                """, new { c = ctx.CompanyId() }));
        }).RequirePerm(Perm.VoucherView);
        g.MapPost("/workers", (HttpContext ctx, Db db, WorkerInput i) => ShopfloorEndpoints.SaveWorkerAsync(ctx, db, null, i, wms: true)).RequirePerm(Perm.CatEdit);
        g.MapPut("/workers/{id:int}", (HttpContext ctx, Db db, int id, WorkerInput i) => ShopfloorEndpoints.SaveWorkerAsync(ctx, db, id, i, wms: true)).RequirePerm(Perm.CatEdit);

        // ---------------- phiếu nhận hàng
        g.MapGet("/receipts", async (HttpContext ctx, Db db, DateTime? from, DateTime? to, int? warehouseId, string? status) =>
        {
            var toDate = (to ?? DateTime.Today).Date;
            var fromDate = (from ?? toDate.AddDays(-30)).Date;
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select r.id, r.receipt_no, r.status, r.started_at, r.done_at, w.code as warehouse_code, o.id as order_id, o.order_no, p.name as partner_name, k.name as worker_name,
                       d.code as device_code, r.voucher_id, v.voucher_no, v.status as voucher_status, r.post_error,
                       (select count(*) from wms_receipt_lines l where l.receipt_id = r.id)::int as lines,
                       (select coalesce(sum(t.quantity), 0) from wms_tasks t where t.receipt_id = r.id and t.status = 'open') as putaway_open,
                       (select coalesce(sum(t.quantity), 0) from wms_tasks t where t.receipt_id = r.id and t.status = 'waiting_qc') as waiting_qc
                from wms_receipts r join warehouses w on w.id = r.warehouse_id join orders o on o.id = r.order_id join partners p on p.id = o.partner_id
                left join shopfloor_workers k on k.id = r.worker_id left join wms_devices d on d.id = r.device_id left join vouchers v on v.id = r.voucher_id
                where r.company_id = @c and (r.status = 'open' or (r.started_at at time zone 'Asia/Ho_Chi_Minh')::date between @fromDate and @toDate)
                  and (@warehouseId::int is null or r.warehouse_id = @warehouseId) and (@status::text is null or r.status = @status)
                order by r.started_at desc limit 2000
                """, new { c = ctx.CompanyId(), fromDate, toDate, warehouseId, status = string.IsNullOrWhiteSpace(status) ? null : status }));
        }).RequirePerm(Perm.VoucherView);

        g.MapGet("/receipts/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var lines = await conn.QueryAsync("""
                select l.id, i.code as item_code, i.name as item_name, i.unit, l.quantity, l.uom, l.uom_qty, l.lot_no, l.expiry_date, l.serials, l.scanned_at, k.name as worker_name
                from wms_receipt_lines l join wms_receipts r on r.id = l.receipt_id join items i on i.id = l.item_id left join shopfloor_workers k on k.id = l.worker_id
                where r.id = @id and r.company_id = @c order by l.id
                """, new { id, c = ctx.CompanyId() });
            var tasks = await conn.QueryAsync("""
                select t.id, t.status, i.code as item_code, t.quantity, fb.code as from_bin_code, b.code as bin_code, sb.code as suggested_bin_code, k.name as worker_name, t.done_at, m.move_no, t.note
                from wms_tasks t join wms_receipts r on r.id = t.receipt_id join items i on i.id = t.item_id left join warehouse_bins fb on fb.id = t.from_bin_id
                left join warehouse_bins b on b.id = t.bin_id left join warehouse_bins sb on sb.id = t.suggested_bin_id left join shopfloor_workers k on k.id = t.worker_id
                left join bin_moves m on m.id = t.bin_move_id
                where r.id = @id and r.company_id = @c order by t.created_at, t.id
                """, new { id, c = ctx.CompanyId() });
            return Results.Ok(new { lines, tasks });
        }).RequirePerm(Perm.VoucherView);

        g.MapPost("/receipts/{id:int}/cancel", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            if (await conn.ExecuteAsync("update wms_receipts set status = 'cancelled', done_at = now() where id = @id and company_id = @c and status = 'open'", new { id, c = ctx.CompanyId() }) == 0)
                throw new ErpException("Phiếu không còn đang mở.", 409);
            await Audit.WriteAsync(conn, null, ctx.CompanyId(), ctx.UserId(), "cancel", "wms_receipts", id, "Huỷ phiếu nhận hàng đang mở");
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);

        // ---------------- việc cất hàng
        g.MapGet("/tasks", async (HttpContext ctx, Db db, int warehouseId, string? status, DateTime? from, DateTime? to) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var wh = await WmsStore.WarehouseAsync(conn, tx, companyId, warehouseId);
            if (wh.Wms) await WmsStore.SyncAsync(conn, tx, companyId, warehouseId);
            object result;
            if (status is null or "open") result = await WmsStore.OpenTasksAsync(conn, tx, companyId, wh);
            else
            {
                var toDate = (to ?? DateTime.Today).Date;
                var fromDate = (from ?? toDate.AddDays(-30)).Date;
                result = await conn.QueryAsync("""
                    select t.id, t.status, i.code as item_code, i.name as item_name, i.unit, t.quantity, fb.code as from_bin_code, b.code as bin_code, sb.code as suggested_bin_code,
                           k.name as worker_name, t.done_at, m.move_no, t.bin_move_id, r.receipt_no, o.order_no, t.note
                    from wms_tasks t join items i on i.id = t.item_id left join warehouse_bins fb on fb.id = t.from_bin_id left join warehouse_bins b on b.id = t.bin_id
                    left join warehouse_bins sb on sb.id = t.suggested_bin_id left join shopfloor_workers k on k.id = t.worker_id left join bin_moves m on m.id = t.bin_move_id
                    left join wms_receipts r on r.id = t.receipt_id left join orders o on o.id = r.order_id
                    where t.company_id = @companyId and t.warehouse_id = @warehouseId and t.status = @status
                      and (t.done_at at time zone 'Asia/Ho_Chi_Minh')::date between @fromDate and @toDate
                    order by t.done_at desc limit 2000
                    """, new { companyId, warehouseId, status, fromDate, toDate }, tx);
            }
            await tx.CommitAsync();
            return Results.Ok(result);
        }).RequirePerm(Perm.VoucherView);

        g.MapPut("/tasks/{id:int}/assign", async (HttpContext ctx, Db db, int id, WmsAssignInput i) =>
        {
            await using var conn = await db.OpenAsync();
            if (i.WorkerId is int w && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from shopfloor_workers where id = @w and company_id = @c and is_active)", new { w, c = ctx.CompanyId() }))
                throw new ErpException("Nhân viên không có hoặc đã nghỉ.");
            if (await conn.ExecuteAsync("update wms_tasks set assigned_worker_id = @WorkerId where id = @id and company_id = @c and status in ('open', 'waiting_qc')", new { i.WorkerId, id, c = ctx.CompanyId() }) == 0)
                throw new ErpException("Việc không còn đang mở.", 409);
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);

        // Bỏ việc cất: hàng để lại vị trí nhận (không lập lại việc).
        g.MapPost("/tasks/{id:int}/skip", async (HttpContext ctx, Db db, int id, WmsSkipInput i) =>
        {
            var note = Clean(i.Note, 300, "Lý do") ?? throw new ErpException("Ghi lý do bỏ việc cất.");
            await using var conn = await db.OpenAsync();
            if (await conn.ExecuteAsync("update wms_tasks set status = 'cancelled', note = @note, done_at = now() where id = @id and company_id = @c and status = 'open'", new { note, id, c = ctx.CompanyId() }) == 0)
                throw new ErpException("Việc không còn đang mở.", 409);
            await Audit.WriteAsync(conn, null, ctx.CompanyId(), ctx.UserId(), "skip", "wms_tasks", id, note);
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);

        // Huỷ cất (việc đã xong / đã bỏ): xoá phiếu điều chuyển vị trí, việc mở lại.
        g.MapPost("/tasks/{id:int}/undo", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var t = await conn.QuerySingleOrDefaultAsync<(int Id, string Status, int? Move, int Wh, int Item)>(
                "select id, status, bin_move_id, warehouse_id, item_id from wms_tasks where id = @id and company_id = @companyId for update", new { id, companyId }, tx);
            if (t.Id == 0) throw new ErpException("Không tìm thấy việc.", 404);
            if (t.Status is not ("done" or "cancelled")) throw new ErpException("Chỉ huỷ được việc đã xong hoặc đã bỏ.", 409);
            if (t.Move is int mid)
            {
                var m = await conn.QuerySingleAsync<(string No, DateTime Date)>("select move_no, move_date::timestamp from bin_moves where id = @mid", new { mid }, tx);
                await VoucherService.EnsurePeriodOpen(conn, tx, companyId, m.Date);
                await conn.ExecuteAsync("update wms_tasks set bin_move_id = null where id = @id; delete from bin_moves where id = @mid", new { id, mid }, tx);
                await BinEndpoints.EnsureBinBalancesAsync(conn, tx, companyId, [(t.Item, t.Wh)]);
                await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "delete", "bin_moves", mid, $"{m.No} (huỷ cất hàng)");
            }
            await conn.ExecuteAsync("""
                update wms_tasks set status = 'open', bin_id = null, suggested_bin_id = null, worker_id = null, done_at = null, client_id = null, note = null where id = @id
                """, new { id }, tx);
            await WmsStore.SyncAsync(conn, tx, companyId, t.Wh);
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);

        // ---------------- in nhãn
        g.MapGet("/labels.pdf", async (HttpContext ctx, Db db, string kind, int? warehouseId, string? ids, int? receiptId, string? format) =>
        {
            var companyId = ctx.CompanyId();
            var list = (ids ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(x => int.TryParse(x, out var n) ? n : 0).Where(n => n > 0).Distinct().ToArray();
            await using var conn = await db.OpenAsync();
            var labels = new List<WmsLabel>();
            using var gen = new QRCoder.QRCodeGenerator();
            byte[] Qr(string text) { using var d = gen.CreateQrCode(text, QRCoder.QRCodeGenerator.ECCLevel.M); return new QRCoder.PngByteQRCode(d).GetGraphic(8); }
            switch (kind)
            {
                case "bin":
                    if (warehouseId is null) throw new ErpException("Chọn kho.");
                    foreach (var b in await conn.QueryAsync<(string Code, string? Name, string Wh, string? Zone)>("""
                            select b.code, b.name, w.code, z.name from warehouse_bins b join warehouses w on w.id = b.warehouse_id left join wms_zones z on z.id = b.zone_id
                            where b.company_id = @companyId and b.warehouse_id = @warehouseId and b.is_active and (cardinality(@list) = 0 or b.id = any(@list)) order by b.walk_seq nulls last, b.code
                            """, new { companyId, warehouseId, list }))
                        labels.Add(new WmsLabel(b.Code, b.Name, $"Kho {b.Wh}{(b.Zone is null ? "" : $" · khu {b.Zone}")}", Qr(WmsCodes.Bin(b.Code)), false, WmsCodes.Bin(b.Code)));
                    break;
                case "item":
                    foreach (var it in await conn.QueryAsync<(string Code, string Name, string Unit, string? Barcode)>("""
                            select code, name, unit, barcode from items where company_id = @companyId and id = any(@list) order by code
                            """, new { companyId, list }))
                    {
                        var text = string.IsNullOrWhiteSpace(it.Barcode) ? WmsCodes.Item(it.Code) : it.Barcode.Trim();
                        labels.Add(new WmsLabel(it.Code, it.Name, $"Đơn vị {it.Unit}", Qr(text), false, text));
                    }
                    break;
                case "lot":
                    if (receiptId is null) throw new ErpException("Chọn phiếu nhận hàng để in nhãn lô.");
                    foreach (var l in await conn.QueryAsync<(string Code, string Name, string? Barcode, string? Lot, DateTime? Expiry, decimal Qty, string Unit)>("""
                            select i.code, i.name, i.barcode, l.lot_no, l.expiry_date::timestamp, l.quantity, i.unit from wms_receipt_lines l join wms_receipts r on r.id = l.receipt_id
                            join items i on i.id = l.item_id where r.id = @receiptId and r.company_id = @companyId and l.lot_no is not null order by l.id
                            """, new { receiptId, companyId }))
                    {
                        var info = $"Lô {l.Lot}{(l.Expiry is DateTime e ? $" · HSD {e:dd'/'MM'/'yyyy}" : "")} · {l.Qty.ToString("#,0.###", CultureInfo.GetCultureInfo("vi-VN"))} {l.Unit}";
                        // Có mã GTIN: nhãn GS1-128 (01) mã sản phẩm, (17) hạn dùng, (10) số lô; không có: QR nội bộ.
                        if (Gtin.To14(l.Barcode?.Trim()) is { } gtin && l.Lot!.All(c => c is >= '!' and <= 'z') && l.Lot!.Length <= 20)
                        {
                            var fields = new List<(string, string)> { ("01", gtin) };
                            if (l.Expiry is DateTime ex) fields.Add(("17", ex.ToString("yyMMdd", CultureInfo.InvariantCulture)));
                            fields.Add(("10", l.Lot));
                            var (values, text) = Code128.Gs1(fields);
                            labels.Add(new WmsLabel(l.Code, l.Name, info, Code128.Png(Code128.Widths(values)), true, text));
                        }
                        else
                        {
                            var text = WmsCodes.Lot(l.Code, l.Lot!, l.Expiry);
                            labels.Add(new WmsLabel(l.Code, l.Name, info, Qr(text), false, text));
                        }
                    }
                    break;
                default: throw new ErpException("Loại nhãn: bin (vị trí), item (mặt hàng), lot (lô của phiếu nhận).");
            }
            if (labels.Count == 0) throw new ErpException("Không có nhãn nào để in.");
            if (labels.Count > 2000) throw new ErpException("Tối đa 2.000 nhãn một lần in.");
            return Results.File(VoucherPrint.WmsLabels(labels, format == "roll"), Pdf.ContentType, "NhanKho.pdf");
        }).RequirePerm(Perm.VoucherView);
    }

    private static async Task<IResult> SaveZoneAsync(HttpContext ctx, Db db, int? id, WmsZoneInput i)
    {
        var companyId = ctx.CompanyId();
        var code = Clean(i.Code, 30, "Mã khu") ?? throw new ErpException("Nhập mã khu.");
        var name = Clean(i.Name, 150, "Tên khu") ?? throw new ErpException("Nhập tên khu.");
        if (i.Kind is null || !WmsRules.ZoneKinds.ContainsKey(i.Kind)) throw new ErpException("Loại khu: nhận hàng, cất trữ, soạn lẻ, chờ kiểm, giao hàng, hàng hỏng.");
        await using var conn = await db.OpenAsync();
        await EnsureWarehouseAsync(conn, null, companyId, i.WarehouseId);
        if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from wms_zones where warehouse_id = @WarehouseId and upper(code) = upper(@code) and id <> coalesce(@id, 0))", new { i.WarehouseId, code, id }))
            throw new ErpException($"Mã khu {code} đã có trong kho.", 409);
        if (id is int zid)
        {
            if (i.Kind != "receiving" && await conn.ExecuteScalarAsync<bool>("select exists(select 1 from warehouses w join warehouse_bins b on b.id = w.wms_receiving_bin_id where b.zone_id = @zid)", new { zid }))
                throw new ErpException("Khu đang chứa vị trí nhận hàng của kho — giữ loại Nhận hàng.");
            if (i.Kind is not ("storage" or "picking") && await conn.ExecuteScalarAsync<bool>("select exists(select 1 from wms_fixed_bins f join warehouse_bins b on b.id = f.bin_id where b.zone_id = @zid)", new { zid }))
                throw new ErpException("Khu có ô cố định của mặt hàng — chỉ đổi sang cất trữ hoặc soạn lẻ.");
            if (await conn.ExecuteAsync("update wms_zones set code = @code, name = @name, kind = @Kind where id = @zid and company_id = @companyId and warehouse_id = @WarehouseId",
                    new { code, name, i.Kind, zid, companyId, i.WarehouseId }) == 0)
                throw new ErpException("Không tìm thấy khu.", 404);
        }
        else id = await conn.ExecuteScalarAsync<int>("insert into wms_zones(company_id, warehouse_id, code, name, kind) values (@companyId, @WarehouseId, @code, @name, @Kind) returning id",
            new { companyId, i.WarehouseId, code, name, i.Kind });
        return Results.Ok(new { id });
    }

    private static async Task<IResult> SaveDeviceAsync(HttpContext ctx, Db db, int? id, WmsDeviceInput i)
    {
        var companyId = ctx.CompanyId();
        var code = Clean(i.Code, 30, "Mã máy") ?? throw new ErpException("Nhập mã máy.");
        var name = Clean(i.Name, 150, "Tên máy") ?? throw new ErpException("Nhập tên máy.");
        await using var conn = await db.OpenAsync();
        await EnsureWarehouseAsync(conn, null, companyId, i.WarehouseId);
        if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from wms_devices where company_id = @companyId and upper(code) = upper(@code) and id <> coalesce(@id, 0))", new { companyId, code, id }))
            throw new ErpException($"Mã máy {code} đã có.", 409);
        string? token = null;
        if (id is int did)
        {
            if (await conn.ExecuteScalarAsync<int?>("select warehouse_id from wms_devices where id = @did and company_id = @companyId", new { did, companyId }) is not int oldWh)
                throw new ErpException("Không tìm thấy máy.", 404);
            if (oldWh != i.WarehouseId && await conn.ExecuteScalarAsync<bool>("select exists(select 1 from wms_receipts where device_id = @did and status = 'open')", new { did }))
                throw new ErpException("Máy còn phiếu nhận đang mở ở kho cũ.", 409);
            await conn.ExecuteAsync("update wms_devices set code = @code, name = @name, warehouse_id = @WarehouseId, is_active = @IsActive where id = @did", new { code, name, i.WarehouseId, i.IsActive, did });
            if (!i.IsActive) await conn.ExecuteAsync("update wms_logins set logout_at = now() where device_id = @did and logout_at is null", new { did });
        }
        else
        {
            token = ShopfloorStore.NewToken();
            id = await conn.ExecuteScalarAsync<int>("""
                insert into wms_devices(company_id, warehouse_id, code, name, token_hash, token_hint, is_active, created_by) values (@companyId, @WarehouseId, @code, @name, @h, @hint, @IsActive, @u) returning id
                """, new { companyId, i.WarehouseId, code, name, h = ShopfloorStore.HashToken(token), hint = token[..6], i.IsActive, u = ctx.UserId() });
        }
        await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), token is null ? "update" : "create", "wms_devices", id!.Value, $"{code} {name}");
        return Results.Ok(new { id, token });
    }
}
