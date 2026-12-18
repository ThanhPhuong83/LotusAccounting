using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record WmsLoginInput(string? Code, string? Pin, string? Badge = null);
public sealed record WmsReceiptStartInput(Guid ClientId, int OrderId);
/// <param name="Code">Mã quét: mã vạch mặt hàng / đơn vị quy đổi, mã hàng, "ITEM:", "LOT:", chuỗi GS1 trên nhãn nhà cung cấp.</param>
/// <param name="Quantity">Số lượng theo đơn vị của mã quét (thùng nếu quét mã vạch thùng); trống = số trong mã GS1 (AI 37) hoặc 1.</param>
public sealed record WmsReceiveLineInput(Guid ClientId, string? Code, decimal? Quantity, string? LotNo, DateTime? ExpiryDate, List<string>? Serials);
public sealed record WmsRemoveLineInput(int LineId);
public sealed record WmsFinishInput(Guid ClientId);
public sealed record WmsPutawayInput(Guid ClientId, string? Bin, decimal Quantity, int? SuggestedBinId);
public sealed record WmsScanInput(string? Code);
/// <param name="Code">Mã hàng quét (như nhận hàng); mã GS1 / "LOT:" mang theo lô, serial.</param>
/// <param name="Quantity">Số lấy theo đơn vị của mã quét; trống = số trong mã GS1 hoặc 1.</param>
public sealed record WmsPickConfirmInput(Guid ClientId, string? Bin, string? Code, string? LotNo, decimal? Quantity, List<string>? Serials);
public sealed record WmsPickShortInput(Guid ClientId, string? Note);
public sealed record WmsPackInput(Guid ClientId, string? Code, string? LotNo, decimal? Quantity);
/// <param name="FromBin">Ô lấy hàng (khu cất trữ); <paramref name="ToBin"/>: ô cố định được bổ sung (quét để xác nhận).</param>
public sealed record WmsReplConfirmInput(Guid ClientId, string? FromBin, string? Code, string? LotNo, decimal? Quantity, string? ToBin);
/// <param name="Quantity">Số đếm theo đơn vị của mã quét (thùng nếu quét mã vạch thùng); trống = số trong mã GS1 hoặc 1.</param>
public sealed record WmsCountScanInput(Guid ClientId, string? Bin, string? Code, string? LotNo, string? Serial, decimal? Quantity);
public sealed record WmsCountBinInput(string? Bin);

/// <summary>
/// Máy cầm tay của kho (307): xác thực bằng mã máy (header X-Wms-Token), nhân viên kho đăng nhập bằng mã nhân viên + PIN (hoặc thẻ) — danh mục công nhân dùng chung
/// với điều hành xưởng. Nhận hàng theo đơn mua (quét mã, số lượng, lô, hạn dùng, serial) → xong thì lập hoá đơn mua; cất hàng theo việc có gợi ý vị trí.
/// Thao tác ghi có client_id để máy gửi lại khi mất mạng mà máy chủ không ghi hai lần.
/// </summary>
public static class WmsDeviceEndpoints
{
    private sealed record Device(int Id, int CompanyId, int WarehouseId, string Code, string Name, int CreatedBy, string CompanyName);

    private static async Task<Device> AuthAsync(HttpContext ctx, NpgsqlConnection conn)
    {
        var token = ctx.Request.Headers["X-Wms-Token"].ToString();
        if (string.IsNullOrWhiteSpace(token)) throw new ErpException("Chưa gắn mã máy.", 401);
        var d = await conn.QuerySingleOrDefaultAsync<Device>("""
            update wms_devices d set last_seen = now() from companies c where c.id = d.company_id and d.token_hash = @h and d.is_active
            returning d.id as "Id", d.company_id as "CompanyId", d.warehouse_id as "WarehouseId", d.code as "Code", d.name as "Name", d.created_by as "CreatedBy", c.name as "CompanyName"
            """, new { h = ShopfloorStore.HashToken(token) }) ?? throw new ErpException("Mã máy không đúng hoặc máy đã ngừng dùng.", 401);
        if (!AppModules.IsOn(await ModuleEndpoints.OfAsync(conn, d.CompanyId), WmsStore.Module)) throw new ErpException("Đơn vị chưa bật quản lý kho theo việc.", 403);
        if (!await conn.ExecuteScalarAsync<bool>("select wms from warehouses where id = @WarehouseId", new { d.WarehouseId }))
            throw new ErpException("Kho của máy chưa bật quản lý theo việc.", 403);
        return d;
    }

    private static Task<(int Id, string Code, string Name)?> WorkerAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, int deviceId)
        => conn.QuerySingleOrDefaultAsync<(int Id, string Code, string Name)?>("""
            select k.id, k.code, k.name from wms_logins l join shopfloor_workers k on k.id = l.worker_id where l.device_id = @deviceId and l.logout_at is null and k.is_active
            """, new { deviceId }, tx);

    private static async Task<int> RequireWorkerAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, Device d)
        => (await WorkerAsync(conn, tx, d.Id))?.Id ?? throw new ErpException("Đăng nhập nhân viên kho trước.", 403);

    private sealed record Hit(int ItemId, string ItemCode, string ItemName, string Unit, string? Uom, decimal Factor);
    private sealed record Resolved(int ItemId, string ItemCode, string ItemName, string Unit, string? Uom, decimal Factor, string? Lot, DateTime? Expiry, string? Serial, decimal? Count);

    /// <summary>Tìm mặt hàng theo mã quét: GS1 (GTIN khớp mã vạch mặt hàng / đơn vị quy đổi), "LOT:", "ITEM:", mã vạch, mã hàng.</summary>
    private static async Task<Resolved> ResolveItemAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, int companyId, string? code)
    {
        var raw = (code ?? "").Trim();
        if (raw.Length == 0) throw new ErpException("Quét hoặc nhập mã hàng.");
        string? lot = null, serial = null; DateTime? expiry = null; decimal? count = null;
        string? barcode = null, itemCode = null;
        if (WmsCodes.Parse(raw) is { } p)
        {
            if (p.Kind == "bin") throw new ErpException("Đây là mã vị trí — quét mã hàng.");
            itemCode = p.Code; lot = p.Lot; expiry = p.Expiry;
        }
        else if (Gs1.LooksLike(raw) && Gs1.Parse(raw) is { } g)
        {
            if (g.Gtin is null) throw new ErpException(g.Sscc is not null ? "Đây là mã thùng / pallet (SSCC) — quét mã hàng trên thùng." : "Mã GS1 không có mã sản phẩm (GTIN) hợp lệ.");
            barcode = g.Gtin; lot = g.Lot; expiry = g.Expiry; serial = g.Serial; count = g.Count;
        }
        else { barcode = raw; itemCode = raw; }
        // Mã vạch so cả dạng GTIN-14 (bỏ số 0 đầu).
        var hit = await conn.QueryFirstOrDefaultAsync<Hit>("""
            select i.id as "ItemId", i.code as "ItemCode", i.name as "ItemName", i.unit as "Unit", u.unit as "Uom", coalesce(u.factor, 1) as "Factor"
            from items i left join item_units u on u.item_id = i.id and @barcode::text is not null
                 and (u.barcode = @barcode or ltrim(u.barcode, '0') = ltrim(@barcode, '0') and u.barcode ~ '^[0-9]+$')
            where i.company_id = @companyId and i.is_active and i.item_type <> 'service'
              and (u.id is not null
                   or @barcode::text is not null and (i.barcode = @barcode or i.barcode ~ '^[0-9]+$' and ltrim(i.barcode, '0') = ltrim(@barcode, '0'))
                   or @itemCode::text is not null and upper(i.code) = upper(@itemCode))
            order by (u.id is not null) desc, (i.barcode = @barcode) desc limit 1
            """, new { companyId, barcode, itemCode }, tx)
            ?? throw new ErpException($"Không tìm thấy mặt hàng có mã {raw}.");
        return new Resolved(hit.ItemId, hit.ItemCode, hit.ItemName, hit.Unit, hit.Uom, hit.Factor, lot, expiry, serial, count);
    }

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/wms-device");

        g.MapGet("/me", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var d = await AuthAsync(ctx, conn);
            var wh = await WmsStore.WarehouseAsync(conn, null, d.CompanyId, d.WarehouseId);
            var w = await WorkerAsync(conn, null, d.Id);
            return Results.Ok(new
            {
                id = d.Id, code = d.Code, name = d.Name, company_name = d.CompanyName, server_time = DateTime.UtcNow,
                warehouse = new { id = wh.Id, code = wh.Code, name = wh.Name },
                receiving_bin = await conn.ExecuteScalarAsync<string?>("select code from warehouse_bins where id = @ReceivingBinId", new { wh.ReceivingBinId }),
                login_mode = await conn.ExecuteScalarAsync<string?>("select station_login from company_settings where company_id = @CompanyId", new { d.CompanyId }) ?? "pin",
                worker = w is { } x ? new { id = x.Id, code = x.Code, name = x.Name } : null,
                open_receipts = await conn.ExecuteScalarAsync<int>("select count(*) from wms_receipts where warehouse_id = @WarehouseId and status = 'open'", new { d.WarehouseId }),
                open_tasks = await conn.ExecuteScalarAsync<int>("select count(*) from wms_tasks where warehouse_id = @WarehouseId and status = 'open'", new { d.WarehouseId }),
                open_picks = await conn.ExecuteScalarAsync<int>("select count(*) from wms_picks where warehouse_id = @WarehouseId and status in ('open', 'picked')", new { d.WarehouseId }),
                open_repl = await conn.ExecuteScalarAsync<int>("select count(*) from wms_replenishments where warehouse_id = @WarehouseId and status = 'open'", new { d.WarehouseId }),
                open_counts = await conn.ExecuteScalarAsync<int>("select count(*) from stocktakes where warehouse_id = @WarehouseId and by_bin and status = 'draft'", new { d.WarehouseId }),
            });
        });

        g.MapPost("/login", async (HttpContext ctx, Db db, WmsLoginInput i) =>
        {
            await using var conn = await db.OpenAsync();
            var d = await AuthAsync(ctx, conn);
            await using var tx = await conn.BeginTransactionAsync();
            int workerId; string name;
            if (await conn.ExecuteScalarAsync<string?>("select station_login from company_settings where company_id = @CompanyId", new { d.CompanyId }, tx) == "badge")
            {
                var badge = (i.Badge ?? i.Code ?? "").Trim();
                var bw = await conn.QuerySingleOrDefaultAsync<(int Id, string Name)?>("select id, name from shopfloor_workers where company_id = @CompanyId and badge_no = @badge and is_active", new { d.CompanyId, badge }, tx)
                    ?? throw new ErpException("Thẻ không có trong danh sách nhân viên đang làm.", 401);
                (workerId, name) = bw;
            }
            else
            {
                var w = await conn.QuerySingleOrDefaultAsync<(int Id, string Name, string? Pin, DateTime? Locked, bool Active)>(
                    "select id, name, pin_hash, locked_until, is_active from shopfloor_workers where company_id = @CompanyId and code = @code for update", new { d.CompanyId, code = (i.Code ?? "").Trim() }, tx);
                if (w.Id == 0 || !w.Active || w.Pin is null) throw new ErpException("Mã nhân viên hoặc PIN không đúng.", 401);
                if (w.Locked > DateTime.UtcNow) throw new ErpException("Nhập sai PIN nhiều lần. Đợi 5 phút hoặc báo trưởng kho.", 429);
                if (!PasswordHasher.Verify(i.Pin ?? "", w.Pin))
                {
                    await conn.ExecuteAsync("update shopfloor_workers set failed_count = failed_count + 1, locked_until = case when failed_count + 1 >= 5 then now() + interval '5 minutes' end where id = @Id", new { w.Id }, tx);
                    await tx.CommitAsync();
                    throw new ErpException("Mã nhân viên hoặc PIN không đúng.", 401);
                }
                await conn.ExecuteAsync("update shopfloor_workers set failed_count = 0, locked_until = null where id = @Id", new { w.Id }, tx);
                (workerId, name) = (w.Id, w.Name);
            }
            // Một máy một người; một người chỉ ở một máy.
            await conn.ExecuteAsync("""
                update wms_logins set logout_at = now() where (device_id = @d or worker_id = @w) and logout_at is null;
                insert into wms_logins(device_id, worker_id) values (@d, @w)
                """, new { d = d.Id, w = workerId }, tx);
            await tx.CommitAsync();
            return Results.Ok(new { id = workerId, name });
        });

        g.MapPost("/logout", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var d = await AuthAsync(ctx, conn);
            await conn.ExecuteAsync("update wms_logins set logout_at = now() where device_id = @Id and logout_at is null", new { d.Id });
            return Results.Ok();
        });

        // Đơn mua đang thực hiện còn hàng phải nhận ở kho của máy (đơn cần duyệt mà chưa duyệt: báo, không nhận).
        g.MapGet("/orders", async (HttpContext ctx, Db db, string? q) =>
        {
            await using var conn = await db.OpenAsync();
            var d = await AuthAsync(ctx, conn);
            var rows = (await conn.QueryAsync<(int Id, string No, DateTime? Delivery, string Partner, decimal Remaining, int Lines)>("""
                select o.id, o.order_no, o.delivery_date::timestamp, p.name, sum(greatest(0, ol.quantity - coalesce(x.q, 0))), count(*) filter (where ol.quantity > coalesce(x.q, 0))::int
                from orders o join order_lines ol on ol.order_id = o.id join items i on i.id = ol.item_id join partners p on p.id = o.partner_id
                left join lateral (select sum(trade_order_qty(v.voucher_type, t.quantity)) as q from trade_lines t join vouchers v on v.id = t.voucher_id
                                   where t.order_line_id = ol.id and t.delivery_line_id is null and (v.status = 'posted' or exists(select 1 from wms_receipts r where r.voucher_id = v.id and r.status = 'done'))) x on true
                where o.company_id = @CompanyId and o.kind = 'PO' and o.status = 'open' and i.item_type <> 'service' and (ol.warehouse_id is null or ol.warehouse_id = @WarehouseId)
                  and (@q::text is null or o.order_no ilike '%' || @q || '%' or p.name ilike '%' || @q || '%' or p.code ilike '%' || @q || '%')
                group by o.id, o.order_no, o.delivery_date, p.name
                having sum(greatest(0, ol.quantity - coalesce(x.q, 0))) > 0
                order by o.delivery_date nulls last, o.order_no limit 100
                """, new { d.CompanyId, d.WarehouseId, q = string.IsNullOrWhiteSpace(q) ? null : q.Trim() })).ToList();
            var list = new List<object>();
            foreach (var r in rows)
                list.Add(new { id = r.Id, order_no = r.No, delivery_date = r.Delivery, partner_name = r.Partner, remaining = r.Remaining, lines = r.Lines,
                    blocked = await ApprovalEndpoints.BlockingRuleAsync(conn, null, d.CompanyId, orderId: r.Id) });
            return Results.Ok(list);
        });

        // Bắt đầu nhận theo đơn: phiếu đang mở của đơn ở kho này thì dùng tiếp.
        g.MapPost("/receipts", async (HttpContext ctx, Db db, WmsReceiptStartInput i) =>
        {
            await using var conn = await db.OpenAsync();
            var d = await AuthAsync(ctx, conn);
            await using var tx = await conn.BeginTransactionAsync();
            var workerId = await RequireWorkerAsync(conn, tx, d);
            if (await conn.ExecuteScalarAsync<int?>("select id from wms_receipts where client_id = @ClientId", new { i.ClientId }, tx) is int same) { await tx.CommitAsync(); return Results.Ok(new { id = same }); }
            await conn.ExecuteAsync("select 1 from orders where id = @OrderId for update", new { i.OrderId }, tx);
            if (await conn.ExecuteScalarAsync<int?>("select id from wms_receipts where order_id = @OrderId and warehouse_id = @WarehouseId and status = 'open'", new { i.OrderId, d.WarehouseId }, tx) is int open)
            { await tx.CommitAsync(); return Results.Ok(new { id = open }); }
            var o = await conn.QuerySingleOrDefaultAsync<(string Status, string Kind)>("select status, kind from orders where id = @OrderId and company_id = @CompanyId", new { i.OrderId, d.CompanyId }, tx);
            if (o.Kind != "PO") throw new ErpException("Không tìm thấy đơn mua.", 404);
            if (o.Status != "open") throw new ErpException("Đơn mua không còn đang thực hiện.");
            if (await ApprovalEndpoints.BlockingRuleAsync(conn, tx, d.CompanyId, orderId: i.OrderId) is { } rule) throw new ErpException($"Đơn mua chưa được duyệt theo quy trình \"{rule}\".");
            var wh = await WmsStore.WarehouseAsync(conn, tx, d.CompanyId, d.WarehouseId);
            if (wh.ReceivingBinId is not int rb) throw new ErpException("Kho chưa chọn vị trí nhận hàng — báo văn phòng.");
            if ((await WmsStore.OrderLinesAsync(conn, tx, d.CompanyId, i.OrderId, d.WarehouseId)).Count == 0) throw new ErpException("Đơn không có hàng nhận ở kho này.");
            var no = await WmsStore.NextReceiptNoAsync(conn, tx, d.CompanyId, WmsStore.Today());
            var id = await conn.ExecuteScalarAsync<int>("""
                insert into wms_receipts(company_id, warehouse_id, receipt_no, order_id, device_id, worker_id, receiving_bin_id, client_id)
                values (@CompanyId, @WarehouseId, @no, @OrderId, @dev, @workerId, @rb, @ClientId) returning id
                """, new { d.CompanyId, d.WarehouseId, no, i.OrderId, dev = d.Id, workerId, rb, i.ClientId }, tx);
            await tx.CommitAsync();
            return Results.Ok(new { id, receipt_no = no });
        });

        g.MapGet("/receipts", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var d = await AuthAsync(ctx, conn);
            return Results.Ok(await conn.QueryAsync("""
                select r.id, r.receipt_no, o.order_no, p.name as partner_name, r.started_at, k.name as worker_name, (select count(*) from wms_receipt_lines l where l.receipt_id = r.id)::int as lines
                from wms_receipts r join orders o on o.id = r.order_id join partners p on p.id = o.partner_id left join shopfloor_workers k on k.id = r.worker_id
                where r.warehouse_id = @WarehouseId and r.status = 'open' order by r.started_at
                """, new { d.WarehouseId }));
        });

        g.MapGet("/receipts/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var d = await AuthAsync(ctx, conn);
            return Results.Ok(await ReceiptAsync(conn, null, d, id));
        });

        g.MapPost("/receipts/{id:int}/lines", async (HttpContext ctx, Db db, int id, WmsReceiveLineInput i) =>
        {
            await using var conn = await db.OpenAsync();
            var d = await AuthAsync(ctx, conn);
            await using var tx = await conn.BeginTransactionAsync();
            var workerId = await RequireWorkerAsync(conn, tx, d);
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from wms_receipt_lines where client_id = @ClientId)", new { i.ClientId }, tx))
            { await tx.CommitAsync(); return Results.Ok(await ReceiptAsync(conn, null, d, id)); }
            var r = await conn.QuerySingleOrDefaultAsync<(int Id, int OrderId, string Status)>(
                "select id, order_id, status from wms_receipts where id = @id and warehouse_id = @WarehouseId for update", new { id, d.WarehouseId }, tx);
            if (r.Id == 0) throw new ErpException("Không tìm thấy phiếu nhận hàng.", 404);
            if (r.Status != "open") throw new ErpException("Phiếu nhận hàng đã xong hoặc đã huỷ.", 409);
            var it = await ResolveItemAsync(conn, tx, d.CompanyId, i.Code);
            var flags = await conn.QuerySingleAsync<(bool Lot, bool Expiry, bool Serial)>("select track_lot, track_expiry, track_serial from items where id = @ItemId", new { it.ItemId }, tx);
            var uomQty = i.Quantity ?? it.Count ?? 1;
            if (uomQty <= 0 || decimal.Round(uomQty, 3) != uomQty) throw new ErpException("Số lượng lớn hơn 0, tối đa 3 số lẻ.");
            var qty = decimal.Round(uomQty * it.Factor, 3);
            var lot = string.IsNullOrWhiteSpace(i.LotNo) ? it.Lot : i.LotNo.Trim();
            var expiry = i.ExpiryDate?.Date ?? it.Expiry;
            var serials = (i.Serials ?? []).Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
            if (serials.Count == 0 && it.Serial is not null) serials.Add(it.Serial);
            if (lot?.Length > 60) throw new ErpException("Số lô tối đa 60 ký tự.");
            if (flags.Expiry && expiry is null) throw new ErpException($"{it.ItemCode} theo dõi hạn dùng: nhập hạn dùng.");
            if (flags.Serial)
            {
                if (qty != decimal.Truncate(qty) || serials.Count != (int)qty) throw new ErpException($"{it.ItemCode} theo dõi serial: quét đủ {qty:#,0.###} serial (đang có {serials.Count}).");
                if (serials.Distinct(StringComparer.OrdinalIgnoreCase).Count() != serials.Count) throw new ErpException("Serial bị trùng.");
            }
            else if (serials.Count > 0) throw new ErpException($"{it.ItemCode} không theo dõi serial.");
            if (!flags.Lot && !flags.Expiry) { lot = null; expiry = null; }
            // Mặt hàng phải có trên đơn; không vượt số đặt quá mức cho phép.
            var olines = await WmsStore.OrderLinesAsync(conn, tx, d.CompanyId, r.OrderId, d.WarehouseId);
            var wl = olines.Select(o => new WmsOrderLine(o.Id, o.ItemId, o.Quantity, o.Received)).ToList();
            if (!wl.Any(o => o.ItemId == it.ItemId)) throw new ErpException($"{it.ItemCode} {it.ItemName} không có trên đơn mua (ở kho này).");
            var here = await conn.ExecuteScalarAsync<decimal>("select coalesce(sum(quantity), 0) from wms_receipt_lines where receipt_id = @id and item_id = @ItemId", new { id, it.ItemId }, tx);
            var others = (await WmsStore.OpenReceiptQtyAsync(conn, tx, r.OrderId, d.WarehouseId, id)).GetValueOrDefault(it.ItemId);
            var tol = await WmsStore.TolerancePercentAsync(conn, tx, d.CompanyId);
            var max = WmsRules.MaxReceivable(wl, it.ItemId, tol) - here - others;
            if (qty > max)
                throw new ErpException($"{it.ItemCode}: nhận {qty:#,0.###} vượt số còn phải nhận {Math.Max(0, max):#,0.###}{(tol > 0 ? $" (đã gồm mức cho phép {tol:0.##}%)" : "")}. Báo văn phòng sửa đơn mua.");
            if (serials.Count > 0 && await conn.ExecuteScalarAsync<string?>("""
                    select s from unnest(@serials::text[]) s where exists(select 1 from wms_receipt_lines l join wms_receipts r on r.id = l.receipt_id
                        where r.status = 'open' and l.item_id = @ItemId and upper(s) = any(select upper(x) from unnest(l.serials) x)) limit 1
                    """, new { serials = serials.ToArray(), it.ItemId }, tx) is { } dupSerial)
                throw new ErpException($"Serial {dupSerial} đã quét ở phiếu nhận đang mở.");
            await conn.ExecuteAsync("""
                insert into wms_receipt_lines(receipt_id, item_id, quantity, uom, uom_qty, lot_no, expiry_date, serials, worker_id, client_id)
                values (@id, @ItemId, @qty, @Uom, @uomQty, @lot, @expiry, @serials, @workerId, @ClientId)
                """, new { id, it.ItemId, qty, it.Uom, uomQty = it.Uom is null ? (decimal?)null : uomQty, lot, expiry, serials = serials.Count == 0 ? null : serials.ToArray(), workerId, i.ClientId }, tx);
            await tx.CommitAsync();
            return Results.Ok(await ReceiptAsync(conn, null, d, id));
        });

        g.MapPost("/receipts/{id:int}/remove", async (HttpContext ctx, Db db, int id, WmsRemoveLineInput i) =>
        {
            await using var conn = await db.OpenAsync();
            var d = await AuthAsync(ctx, conn);
            await RequireWorkerAsync(conn, null, d);
            if (await conn.ExecuteAsync("""
                    delete from wms_receipt_lines l using wms_receipts r where l.id = @LineId and l.receipt_id = r.id and r.id = @id and r.warehouse_id = @WarehouseId and r.status = 'open'
                    """, new { i.LineId, id, d.WarehouseId }) == 0)
                throw new ErpException("Không xoá được dòng (phiếu đã xong hoặc dòng không còn).", 409);
            return Results.Ok(await ReceiptAsync(conn, null, d, id));
        });

        g.MapPost("/receipts/{id:int}/finish", async (HttpContext ctx, Db db, TradeService trades, int id, WmsFinishInput i) =>
        {
            await using var conn = await db.OpenAsync();
            var d = await AuthAsync(ctx, conn);
            await using var tx = await conn.BeginTransactionAsync();
            var workerId = await RequireWorkerAsync(conn, tx, d);
            if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from wms_receipts where id = @id and warehouse_id = @WarehouseId)", new { id, d.WarehouseId }, tx))
                throw new ErpException("Không tìm thấy phiếu nhận hàng.", 404);
            var r = await WmsStore.FinishReceiptAsync(conn, tx, trades, d.CompanyId, d.CreatedBy, id, workerId);
            await tx.CommitAsync();
            return Results.Ok(r);
        });

        g.MapPost("/receipts/{id:int}/cancel", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var d = await AuthAsync(ctx, conn);
            await RequireWorkerAsync(conn, null, d);
            if (await conn.ExecuteAsync("update wms_receipts set status = 'cancelled', done_at = now() where id = @id and warehouse_id = @WarehouseId and status = 'open'", new { id, d.WarehouseId }) == 0)
                throw new ErpException("Phiếu không còn đang mở.", 409);
            return Results.Ok();
        });

        // Việc cất hàng của kho (chưa giao ai hoặc giao người đang đăng nhập), kèm vị trí gợi ý.
        g.MapGet("/tasks", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var d = await AuthAsync(ctx, conn);
            await using var tx = await conn.BeginTransactionAsync();
            await WmsStore.SyncAsync(conn, tx, d.CompanyId, d.WarehouseId);
            var w = await WorkerAsync(conn, tx, d.Id);
            var rows = await WmsStore.OpenTasksAsync(conn, tx, d.CompanyId, await WmsStore.WarehouseAsync(conn, tx, d.CompanyId, d.WarehouseId), w?.Id ?? -1);
            await tx.CommitAsync();
            return Results.Ok(rows);
        });

        g.MapPost("/tasks/{id:int}/done", async (HttpContext ctx, Db db, int id, WmsPutawayInput i) =>
        {
            await using var conn = await db.OpenAsync();
            var d = await AuthAsync(ctx, conn);
            await using var tx = await conn.BeginTransactionAsync();
            var workerId = await RequireWorkerAsync(conn, tx, d);
            await WmsStore.SyncAsync(conn, tx, d.CompanyId, d.WarehouseId);
            var r = await WmsStore.PutawayAsync(conn, tx, d.CompanyId, d.CreatedBy, d.WarehouseId, id, i.Bin, i.Quantity, i.SuggestedBinId, workerId, i.ClientId);
            await tx.CommitAsync();
            return Results.Ok(r);
        });

        // ---------------- soạn hàng (308)
        // Đợt soạn và phiếu soạn đang mở của kho (chưa giao ai hoặc giao người đang đăng nhập).
        g.MapGet("/picks", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var d = await AuthAsync(ctx, conn);
            var w = (await WorkerAsync(conn, null, d.Id))?.Id ?? -1;
            var waves = await conn.QueryAsync("""
                select w.id, w.wave_no, w.note, k.name as assigned_worker_name,
                       (select count(*) from wms_picks p where p.wave_id = w.id and p.status in ('open', 'picked'))::int as picks,
                       (select count(*) from wms_pick_tasks t join wms_picks p on p.id = t.pick_id where p.wave_id = w.id and t.status = 'open')::int as open_tasks
                from wms_waves w left join shopfloor_workers k on k.id = w.assigned_worker_id
                where w.warehouse_id = @WarehouseId and w.status = 'open' and (w.assigned_worker_id is null or w.assigned_worker_id = @w) order by w.created_at
                """, new { d.WarehouseId, w });
            var picks = await conn.QueryAsync(WmsPickStore.PickListSql + """
                 where p.warehouse_id = @WarehouseId and p.status in ('open', 'picked') and (p.assigned_worker_id is null or p.assigned_worker_id = @w)
                 order by p.status, p.due_date nulls last, p.created_at
                """, new { d.WarehouseId, w });
            return Results.Ok(new { waves, picks });
        });

        g.MapGet("/picks/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var d = await AuthAsync(ctx, conn);
            return Results.Ok(await WmsPickStore.DetailAsync(conn, null, d.CompanyId, id, d.WarehouseId));
        });

        // Việc soạn đang mở của một đợt hoặc một phiếu, theo thứ tự đi.
        g.MapGet("/pick-route", async (HttpContext ctx, Db db, int? waveId, int? pickId) =>
        {
            await using var conn = await db.OpenAsync();
            var d = await AuthAsync(ctx, conn);
            if (waveId is null && pickId is null) throw new ErpException("Chọn đợt soạn hoặc phiếu soạn.");
            return Results.Ok(await WmsPickStore.RouteAsync(conn, null, d.CompanyId, d.WarehouseId, waveId, pickId));
        });

        g.MapPost("/pick-tasks/{id:int}/confirm", async (HttpContext ctx, Db db, int id, WmsPickConfirmInput i) =>
        {
            await using var conn = await db.OpenAsync();
            var d = await AuthAsync(ctx, conn);
            await using var tx = await conn.BeginTransactionAsync();
            var workerId = await RequireWorkerAsync(conn, tx, d);
            var it = await ResolveItemAsync(conn, tx, d.CompanyId, i.Code);
            var uomQty = i.Quantity ?? it.Count ?? 1;
            if (uomQty <= 0 || decimal.Round(uomQty, 3) != uomQty) throw new ErpException("Số lượng lớn hơn 0, tối đa 3 số lẻ.");
            var serials = (i.Serials ?? []).Where(s => !string.IsNullOrWhiteSpace(s)).ToList();
            if (serials.Count == 0 && it.Serial is not null) serials.Add(it.Serial);
            var r = await WmsPickStore.ConfirmAsync(conn, tx, d.CompanyId, d.CreatedBy, d.WarehouseId, id, i.Bin, it.ItemId, string.IsNullOrWhiteSpace(i.LotNo) ? it.Lot : i.LotNo,
                decimal.Round(uomQty * it.Factor, 3), serials, workerId, i.ClientId);
            await tx.CommitAsync();
            return Results.Ok(r);
        });

        g.MapPost("/pick-tasks/{id:int}/short", async (HttpContext ctx, Db db, int id, WmsPickShortInput i) =>
        {
            await using var conn = await db.OpenAsync();
            var d = await AuthAsync(ctx, conn);
            await using var tx = await conn.BeginTransactionAsync();
            var workerId = await RequireWorkerAsync(conn, tx, d);
            var r = await WmsPickStore.ShortAsync(conn, tx, d.CompanyId, d.WarehouseId, id, i.Note, workerId, i.ClientId);
            await tx.CommitAsync();
            return Results.Ok(r);
        });

        g.MapPost("/picks/{id:int}/packages", async (HttpContext ctx, Db db, int id, WmsFinishInput i) =>
        {
            await using var conn = await db.OpenAsync();
            var d = await AuthAsync(ctx, conn);
            await using var tx = await conn.BeginTransactionAsync();
            await RequireWorkerAsync(conn, tx, d);
            var r = await WmsPickStore.NewPackageAsync(conn, tx, d.CompanyId, d.WarehouseId, id, i.ClientId);
            await tx.CommitAsync();
            return Results.Ok(r);
        });

        g.MapPost("/packages/{id:int}/lines", async (HttpContext ctx, Db db, int id, WmsPackInput i) =>
        {
            await using var conn = await db.OpenAsync();
            var d = await AuthAsync(ctx, conn);
            await using var tx = await conn.BeginTransactionAsync();
            var workerId = await RequireWorkerAsync(conn, tx, d);
            var it = await ResolveItemAsync(conn, tx, d.CompanyId, i.Code);
            var uomQty = i.Quantity ?? it.Count ?? 1;
            if (uomQty <= 0 || decimal.Round(uomQty, 3) != uomQty) throw new ErpException("Số lượng lớn hơn 0, tối đa 3 số lẻ.");
            await WmsPickStore.PackAsync(conn, tx, d.CompanyId, d.WarehouseId, id, it.ItemId, string.IsNullOrWhiteSpace(i.LotNo) ? it.Lot : i.LotNo, decimal.Round(uomQty * it.Factor, 3),
                workerId, i.ClientId);
            await tx.CommitAsync();
            return Results.Ok();
        });

        g.MapPost("/packages/{id:int}/remove", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var d = await AuthAsync(ctx, conn);
            await using var tx = await conn.BeginTransactionAsync();
            await RequireWorkerAsync(conn, tx, d);
            await WmsPickStore.RemovePackageAsync(conn, tx, d.CompanyId, d.WarehouseId, id);
            await tx.CommitAsync();
            return Results.Ok();
        });

        // Xác nhận giao: lập chứng từ xuất theo số thực soạn (người lập = người cấp máy, như nhận hàng).
        g.MapPost("/picks/{id:int}/ship", async (HttpContext ctx, Db db, TradeService trades, int id, WmsFinishInput i) =>
        {
            await using var conn = await db.OpenAsync();
            var d = await AuthAsync(ctx, conn);
            await using var tx = await conn.BeginTransactionAsync();
            await RequireWorkerAsync(conn, tx, d);
            if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from wms_picks where id = @id and warehouse_id = @WarehouseId)", new { id, d.WarehouseId }, tx))
                throw new ErpException("Không tìm thấy phiếu soạn.", 404);
            var r = await WmsPickStore.ShipAsync(conn, tx, trades, d.CompanyId, d.CreatedBy, id, true, i.ClientId);
            await tx.CommitAsync();
            return Results.Ok(r);
        });

        // ---------------- bổ sung ô cố định (309)
        // Việc bổ sung đang mở (kiểm tra ô dưới mức trước), chưa giao ai hoặc giao người đang đăng nhập, theo thứ tự đi của ô lấy.
        g.MapGet("/replenishments", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var d = await AuthAsync(ctx, conn);
            await using var tx = await conn.BeginTransactionAsync();
            await WmsReplStore.CheckAsync(conn, tx, d.CompanyId, d.WarehouseId);
            var w = (await WorkerAsync(conn, tx, d.Id))?.Id ?? -1;
            var rows = await WmsReplStore.ListAsync(conn, tx, d.CompanyId, d.WarehouseId, "open", w);
            await tx.CommitAsync();
            return Results.Ok(rows);
        });

        g.MapPost("/repl-tasks/{id:int}/confirm", async (HttpContext ctx, Db db, int id, WmsReplConfirmInput i) =>
        {
            await using var conn = await db.OpenAsync();
            var d = await AuthAsync(ctx, conn);
            await using var tx = await conn.BeginTransactionAsync();
            var workerId = await RequireWorkerAsync(conn, tx, d);
            var it = await ResolveItemAsync(conn, tx, d.CompanyId, i.Code);
            var uomQty = i.Quantity ?? it.Count ?? 1;
            if (uomQty <= 0 || decimal.Round(uomQty, 3) != uomQty) throw new ErpException("Số lượng lớn hơn 0, tối đa 3 số lẻ.");
            var r = await WmsReplStore.ConfirmAsync(conn, tx, d.CompanyId, d.CreatedBy, d.WarehouseId, id, i.FromBin, it.ItemId, string.IsNullOrWhiteSpace(i.LotNo) ? it.Lot : i.LotNo,
                decimal.Round(uomQty * it.Factor, 3), i.ToBin, workerId, i.ClientId);
            await tx.CommitAsync();
            return Results.Ok(r);
        });

        g.MapPost("/repl-tasks/{id:int}/short", async (HttpContext ctx, Db db, int id, WmsPickShortInput i) =>
        {
            await using var conn = await db.OpenAsync();
            var d = await AuthAsync(ctx, conn);
            await using var tx = await conn.BeginTransactionAsync();
            var workerId = await RequireWorkerAsync(conn, tx, d);
            var r = await WmsReplStore.ShortAsync(conn, tx, d.CompanyId, d.WarehouseId, id, i.Note, workerId, i.ClientId);
            await tx.CommitAsync();
            return Results.Ok(r);
        });

        // ---------------- đếm trên máy (309): biên bản kiểm kê / đếm luân phiên theo vị trí đang kiểm của kho; không trả số sổ sách.
        g.MapGet("/counts", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var d = await AuthAsync(ctx, conn);
            return Results.Ok(await WmsCountStore.ListAsync(conn, d.CompanyId, d.WarehouseId, false));
        });

        g.MapGet("/counts/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var d = await AuthAsync(ctx, conn);
            var h = await conn.QuerySingleOrDefaultAsync("""
                select id, stocktake_no, stocktake_date, description, cycle, status from stocktakes where id = @id and warehouse_id = @WarehouseId and by_bin
                """, new { id, d.WarehouseId }) ?? throw new ErpException("Không tìm thấy biên bản kiểm kê.", 404);
            return Results.Ok(new { header = h, bins = await WmsCountStore.BinsAsync(conn, id) });
        });

        g.MapGet("/counts/{id:int}/bins/{binId:int}", async (HttpContext ctx, Db db, int id, int binId) =>
        {
            await using var conn = await db.OpenAsync();
            var d = await AuthAsync(ctx, conn);
            if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from stocktakes where id = @id and warehouse_id = @WarehouseId and by_bin)", new { id, d.WarehouseId }))
                throw new ErpException("Không tìm thấy biên bản kiểm kê.", 404);
            var done = await conn.ExecuteScalarAsync<DateTime?>("select done_at from wms_count_bins where stocktake_id = @id and bin_id = @binId", new { id, binId });
            return Results.Ok(new { done_at = done, scans = await WmsCountStore.ScansAsync(conn, id, binId) });
        });

        g.MapPost("/counts/{id:int}/scan", async (HttpContext ctx, Db db, int id, WmsCountScanInput i) =>
        {
            await using var conn = await db.OpenAsync();
            var d = await AuthAsync(ctx, conn);
            await using var tx = await conn.BeginTransactionAsync();
            var workerId = await RequireWorkerAsync(conn, tx, d);
            var it = await ResolveItemAsync(conn, tx, d.CompanyId, i.Code);
            var uomQty = i.Quantity ?? it.Count ?? 1;
            if (uomQty <= 0 || decimal.Round(uomQty, 3) != uomQty) throw new ErpException("Số lượng lớn hơn 0, tối đa 3 số lẻ.");
            var r = await WmsCountStore.ScanAsync(conn, tx, d.CompanyId, d.WarehouseId, d.Id, workerId, id, i.Bin, it.ItemId, string.IsNullOrWhiteSpace(i.LotNo) ? it.Lot : i.LotNo,
                string.IsNullOrWhiteSpace(i.Serial) ? it.Serial : i.Serial, decimal.Round(uomQty * it.Factor, 3), i.ClientId);
            await tx.CommitAsync();
            return Results.Ok(r);
        });

        g.MapPost("/counts/{id:int}/scans/{scanId:long}/remove", async (HttpContext ctx, Db db, int id, long scanId) =>
        {
            await using var conn = await db.OpenAsync();
            var d = await AuthAsync(ctx, conn);
            await using var tx = await conn.BeginTransactionAsync();
            await RequireWorkerAsync(conn, tx, d);
            await WmsCountStore.RemoveScanAsync(conn, tx, d.CompanyId, d.WarehouseId, id, scanId);
            await tx.CommitAsync();
            return Results.Ok();
        });

        g.MapPost("/counts/{id:int}/bin-done", async (HttpContext ctx, Db db, int id, WmsCountBinInput i) =>
        {
            await using var conn = await db.OpenAsync();
            var d = await AuthAsync(ctx, conn);
            await using var tx = await conn.BeginTransactionAsync();
            var workerId = await RequireWorkerAsync(conn, tx, d);
            var r = await WmsCountStore.BinDoneAsync(conn, tx, d.CompanyId, d.WarehouseId, id, i.Bin, workerId);
            await tx.CommitAsync();
            return Results.Ok(r);
        });

        // Xem thử mã quét: mặt hàng (kèm lô, hạn dùng, serial, số lượng trong mã GS1) hoặc vị trí.
        g.MapPost("/scan", async (HttpContext ctx, Db db, WmsScanInput i) =>
        {
            await using var conn = await db.OpenAsync();
            var d = await AuthAsync(ctx, conn);
            var raw = (i.Code ?? "").Trim();
            if (WmsCodes.Parse(raw) is { Kind: "bin" })
            {
                var b = await WmsStore.FindBinAsync(conn, null, d.CompanyId, d.WarehouseId, raw);
                return Results.Ok(new { kind = "bin", bin_id = b.Id, bin_code = b.Code, zone_kind = b.ZoneKind });
            }
            try
            {
                var it = await ResolveItemAsync(conn, null, d.CompanyId, raw);
                return Results.Ok(new { kind = "item", item_id = it.ItemId, item_code = it.ItemCode, item_name = it.ItemName, unit = it.Unit, uom = it.Uom, factor = it.Factor,
                    lot_no = it.Lot, expiry_date = it.Expiry, serial = it.Serial, count = it.Count });
            }
            catch (ErpException)
            {
                var b = await WmsStore.FindBinAsync(conn, null, d.CompanyId, d.WarehouseId, raw);
                return Results.Ok(new { kind = "bin", bin_id = b.Id, bin_code = b.Code, zone_kind = b.ZoneKind });
            }
        });
    }

    /// <summary>Phiếu nhận: dòng đơn (đặt, đã nhận trước, phiếu này), dòng đã quét.</summary>
    private static async Task<object> ReceiptAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, Device d, int id)
    {
        var r = await conn.QuerySingleOrDefaultAsync<(int Id, string No, int OrderId, string OrderNo, string Partner, string Status)>("""
            select r.id, r.receipt_no, r.order_id, o.order_no, p.name, r.status from wms_receipts r join orders o on o.id = r.order_id join partners p on p.id = o.partner_id
            where r.id = @id and r.warehouse_id = @WarehouseId
            """, new { id, d.WarehouseId }, tx);
        if (r.Id == 0) throw new ErpException("Không tìm thấy phiếu nhận hàng.", 404);
        var olines = await WmsStore.OrderLinesAsync(conn, tx, d.CompanyId, r.OrderId, d.WarehouseId);
        var lines = (await conn.QueryAsync("""
            select l.id, l.item_id, i.code as item_code, i.name as item_name, i.unit, l.quantity, l.uom, l.uom_qty, l.lot_no, l.expiry_date, l.serials, l.scanned_at, k.name as worker_name
            from wms_receipt_lines l join items i on i.id = l.item_id left join shopfloor_workers k on k.id = l.worker_id where l.receipt_id = @id order by l.id desc
            """, new { id }, tx)).ToList();
        var here = lines.GroupBy(l => (int)l.item_id).ToDictionary(x => x.Key, x => x.Sum(l => (decimal)l.quantity));
        var items = olines.GroupBy(o => o.ItemId).Select(x => new
        {
            item_id = x.Key, item_code = x.First().ItemCode, item_name = x.First().ItemName, unit = x.First().Unit,
            track_lot = x.First().TrackLot, track_expiry = x.First().TrackExpiry, track_serial = x.First().TrackSerial,
            ordered = x.Sum(o => o.Quantity), received = x.Sum(o => o.Received), here = here.GetValueOrDefault(x.Key),
        }).ToList();
        return new { id = r.Id, receipt_no = r.No, order_id = r.OrderId, order_no = r.OrderNo, partner_name = r.Partner, status = r.Status, items, lines };
    }
}
