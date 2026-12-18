using System.Data;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Quản lý kho theo việc (307), phần dùng chung giữa văn phòng và máy cầm tay: lập / chỉnh việc cất hàng theo chứng từ nhận đã ghi sổ,
/// gợi ý vị trí cất, lập hoá đơn mua khi nhận hàng xong, xác nhận cất (phiếu điều chuyển vị trí).
/// </summary>
public static class WmsStore
{
    public const string Module = "wms";

    /// <summary>Giờ Việt Nam hôm nay (ngày chứng từ, ngày điều chuyển).</summary>
    public static DateTime Today() => ShopfloorStore.VnNow().Date;

    public sealed record Wh(int Id, string Code, string Name, bool Wms, int? ReceivingBinId, string Rules);

    public static async Task<Wh> WarehouseAsync(IDbConnection conn, IDbTransaction? tx, int companyId, int warehouseId)
        => await conn.QuerySingleOrDefaultAsync<Wh>("""
            select id as "Id", code as "Code", name as "Name", wms as "Wms", wms_receiving_bin_id as "ReceivingBinId", wms_putaway_rules as "Rules"
            from warehouses where id = @warehouseId and company_id = @companyId
            """, new { companyId, warehouseId }, tx) ?? throw new ErpException("Không tìm thấy kho.", 404);

    /// <summary>
    /// Đồng bộ việc cất hàng của kho với chứng từ nhận: theo từng phiếu nhận × mặt hàng × vị trí nhận, số cần cất = số trên dòng hoá đơn mua đã ghi sổ
    /// (mặt hàng phải kiểm: chỉ phần đã kiểm đạt; phần đang chờ kiểm thành một việc "chờ kiểm") trừ số đã cất và đã bỏ. Chứng từ bỏ ghi / xoá / sửa giảm
    /// thì bớt việc đang mở. Khoá theo kho để hai máy cùng xem không lập trùng.
    /// </summary>
    public static async Task SyncAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int warehouseId)
    {
        await conn.ExecuteAsync("select pg_advisory_xact_lock(hashtext('wms:' || @warehouseId::text))", new { warehouseId }, tx);
        var target = (await conn.QueryAsync<(int Receipt, int Item, int Bin, decimal Ready, decimal Waiting)>("""
            select r.id, tl.item_id, tl.bin_id,
                   sum(case when q.id is null then tl.quantity when q.status = 'done' then coalesce(q.accepted_qty, 0) else 0 end),
                   sum(case when q.status = 'pending' then tl.quantity else 0 end)
            from wms_receipts r join vouchers v on v.id = r.voucher_id and v.status = 'posted'
            join trade_lines tl on tl.voucher_id = v.id and tl.warehouse_id = r.warehouse_id and tl.bin_id = r.receiving_bin_id
            join items i on i.id = tl.item_id and i.item_type <> 'service'
            left join qc_inspections q on q.voucher_id = tl.voucher_id and q.line_no = tl.line_no
            where r.company_id = @companyId and r.warehouse_id = @warehouseId and r.status = 'done'
              and (r.done_at > now() - interval '180 days' or exists(select 1 from wms_tasks t where t.receipt_id = r.id and t.status in ('open', 'waiting_qc')))
            group by 1, 2, 3
            """, new { companyId, warehouseId }, tx)).ToDictionary(x => (x.Receipt, x.Item, x.Bin));
        var tasks = (await conn.QueryAsync<(int Id, int Receipt, int Item, int Bin, string Status, decimal Qty)>("""
            select t.id, t.receipt_id, t.item_id, t.from_bin_id, t.status, t.quantity from wms_tasks t
            where t.company_id = @companyId and t.warehouse_id = @warehouseId and t.kind = 'putaway' and t.receipt_id is not null
              and t.receipt_id in (select receipt_id from wms_tasks where company_id = @companyId and warehouse_id = @warehouseId and status in ('open', 'waiting_qc')
                                   union select id from wms_receipts where company_id = @companyId and warehouse_id = @warehouseId and status = 'done' and done_at > now() - interval '180 days')
            order by t.created_at desc, t.id desc
            """, new { companyId, warehouseId }, tx)).ToList();
        var keys = target.Keys.Concat(tasks.Select(t => (t.Receipt, t.Item, t.Bin))).Distinct().ToList();
        foreach (var key in keys)
        {
            var (ready, waiting) = target.TryGetValue(key, out var tg) ? (tg.Ready, tg.Waiting) : (0m, 0m);
            var mine = tasks.Where(t => (t.Receipt, t.Item, t.Bin) == key).ToList();
            // Chờ kiểm: một việc theo số đang chờ.
            var wait = mine.Where(t => t.Status == "waiting_qc").ToList();
            if (wait.Count != 1 || wait[0].Qty != waiting)
            {
                if (wait.Count > 0) await conn.ExecuteAsync("delete from wms_tasks where id = any(@ids)", new { ids = wait.Select(t => t.Id).ToArray() }, tx);
                if (waiting > 0) await InsertAsync(conn, tx, companyId, warehouseId, key.Receipt, key.Item, key.Bin, waiting, "waiting_qc");
            }
            var accounted = mine.Where(t => t.Status is "done" or "cancelled").Sum(t => t.Qty);
            var open = mine.Where(t => t.Status == "open").ToList();
            var need = Math.Max(0, ready - accounted);
            var diff = need - open.Sum(t => t.Qty);
            if (diff > 0) await InsertAsync(conn, tx, companyId, warehouseId, key.Receipt, key.Item, key.Bin, diff, "open");
            // Bớt: việc mới nhất trước.
            foreach (var t in open)
            {
                if (diff >= 0) break;
                var cut = Math.Min(t.Qty, -diff);
                if (cut == t.Qty) await conn.ExecuteAsync("delete from wms_tasks where id = @Id", new { t.Id }, tx);
                else await conn.ExecuteAsync("update wms_tasks set quantity = quantity - @cut where id = @Id", new { cut, t.Id }, tx);
                diff += cut;
            }
        }
    }

    private static Task InsertAsync(IDbConnection conn, IDbTransaction tx, int companyId, int warehouseId, int receiptId, int itemId, int fromBin, decimal qty, string status)
        => conn.ExecuteAsync("""
            insert into wms_tasks(company_id, warehouse_id, kind, status, receipt_id, item_id, quantity, from_bin_id) values (@companyId, @warehouseId, 'putaway', @status, @receiptId, @itemId, @qty, @fromBin)
            """, new { companyId, warehouseId, status, receiptId, itemId, qty, fromBin }, tx);

    /// <summary>Tồn từng vị trí × mặt hàng của kho (bút toán kho có vị trí + phiếu điều chuyển vị trí), mọi ngày.</summary>
    public static async Task<List<WmsBin>> BinsAsync(IDbConnection conn, IDbTransaction? tx, int companyId, int warehouseId)
    {
        var stock = (await conn.QueryAsync<(int Bin, int Item, decimal Qty)>("""
            with f as (
                select bin_id, item_id, qty_in - qty_out as q from stock_entries where company_id = @companyId and warehouse_id = @warehouseId and bin_id is not null
                union all
                select l.from_bin_id, l.item_id, -l.quantity from bin_moves m join bin_move_lines l on l.move_id = m.id
                where m.company_id = @companyId and m.warehouse_id = @warehouseId and l.from_bin_id is not null
                union all
                select l.to_bin_id, l.item_id, l.quantity from bin_moves m join bin_move_lines l on l.move_id = m.id
                where m.company_id = @companyId and m.warehouse_id = @warehouseId and l.to_bin_id is not null)
            select bin_id, item_id, sum(q) from f group by 1, 2 having sum(q) <> 0
            """, new { companyId, warehouseId }, tx)).ToLookup(x => x.Bin);
        var bins = await conn.QueryAsync<(int Id, string Code, string? Kind, int? Seq, decimal? Cap)>("""
            select b.id, b.code, z.kind, b.walk_seq, b.capacity from warehouse_bins b left join wms_zones z on z.id = b.zone_id
            where b.company_id = @companyId and b.warehouse_id = @warehouseId and b.is_active
            """, new { companyId, warehouseId }, tx);
        return [.. bins.Select(b =>
        {
            var items = stock[b.Id].ToDictionary(x => x.Item, x => x.Qty);
            return new WmsBin(b.Id, b.Code, b.Kind, b.Seq, b.Cap, items.Values.Sum(), items);
        })];
    }

    /// <summary>
    /// Việc cất đang mở / chờ kiểm của kho, kèm vị trí gợi ý (tính lần lượt theo thứ tự việc — chỗ đã gợi ý cho việc trước không gợi ý lại).
    /// <paramref name="workerId"/>: chỉ việc chưa giao ai hoặc giao người này (máy cầm tay).
    /// </summary>
    public static async Task<List<Dictionary<string, object?>>> OpenTasksAsync(IDbConnection conn, IDbTransaction? tx, int companyId, Wh wh, int? workerId = null)
    {
        var rows = (await conn.QueryAsync("""
            select t.id, t.status, t.item_id, i.code as item_code, i.name as item_name, i.unit, t.quantity, t.from_bin_id, fb.code as from_bin_code,
                   r.receipt_no, o.order_no, p.name as partner_name, t.assigned_worker_id, aw.name as assigned_worker_name, t.created_at,
                   (select string_agg(distinct tl.lot_no, ', ') from trade_lines tl where tl.voucher_id = r.voucher_id and tl.item_id = t.item_id and tl.lot_no is not null) as lots
            from wms_tasks t join items i on i.id = t.item_id left join warehouse_bins fb on fb.id = t.from_bin_id
            left join wms_receipts r on r.id = t.receipt_id left join orders o on o.id = r.order_id left join partners p on p.id = o.partner_id
            left join shopfloor_workers aw on aw.id = t.assigned_worker_id
            where t.company_id = @companyId and t.warehouse_id = @Id and t.status in ('open', 'waiting_qc')
              and (@workerId::int is null or t.assigned_worker_id is null or t.assigned_worker_id = @workerId)
            order by t.status, t.created_at, t.id
            """, new { companyId, wh.Id, workerId }, tx)).Select(r => new Dictionary<string, object?>((IDictionary<string, object?>)r)).ToList();
        var bins = await BinsAsync(conn, tx, companyId, wh.Id);
        var fixedBins = (await conn.QueryAsync<(int Item, int Bin)>("select item_id, bin_id from wms_fixed_bins where warehouse_id = @Id", new { wh.Id }, tx)).ToDictionary(x => x.Item, x => x.Bin);
        var rules = wh.Rules.Split(',');
        foreach (var r in rows)
        {
            r["suggested_bin_id"] = null; r["suggested_bin_code"] = null;
            if ((string)r["status"]! != "open") continue;
            var item = (int)r["item_id"]!;
            var qty = (decimal)r["quantity"]!;
            var s = WmsRules.Suggest(rules, item, qty, fixedBins.TryGetValue(item, out var fb) ? fb : null, wh.ReceivingBinId, bins);
            if (s is null) continue;
            r["suggested_bin_id"] = s.Id; r["suggested_bin_code"] = s.Code;
            bins[bins.FindIndex(b => b.Id == s.Id)] = WmsRules.Add(s, item, qty);
        }
        return rows;
    }

    public sealed record BinRef(int Id, string Code, string? ZoneKind, bool Active);

    /// <summary>Tìm vị trí của kho theo mã quét ("LOC:mã" hoặc mã).</summary>
    public static async Task<BinRef> FindBinAsync(IDbConnection conn, IDbTransaction? tx, int companyId, int warehouseId, string? scanned)
    {
        var raw = (scanned ?? "").Trim();
        if (raw.Length == 0) throw new ErpException("Quét hoặc nhập mã vị trí.");
        var code = WmsCodes.Parse(raw) is { Kind: "bin" } p ? p.Code : raw;
        return await conn.QuerySingleOrDefaultAsync<BinRef>("""
            select b.id as "Id", b.code as "Code", z.kind as "ZoneKind", b.is_active as "Active" from warehouse_bins b left join wms_zones z on z.id = b.zone_id
            where b.company_id = @companyId and b.warehouse_id = @warehouseId and upper(b.code) = upper(@code)
            """, new { companyId, warehouseId, code }, tx) ?? throw new ErpException($"Không có vị trí {code} trong kho này.");
    }

    /// <summary>
    /// Xác nhận cất một việc: vị trí đích phải thuộc kho, ở khu cất trữ / soạn lẻ (hoặc chưa gắn khu), khác vị trí nhận; số ≤ số của việc —
    /// cất một phần thì phần còn lại thành việc mới. Lập phiếu điều chuyển vị trí ngày hôm nay (kiểm sức chứa, tồn vị trí như phiếu lập tay).
    /// </summary>
    public static async Task<object> PutawayAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, int warehouseId, int taskId, string? binCode,
        decimal quantity, int? suggestedBinId, int? workerId, Guid? clientId)
    {
        if (clientId is Guid cid && await conn.QuerySingleOrDefaultAsync<(int Id, string? No)?>(
                "select t.id, m.move_no from wms_tasks t left join bin_moves m on m.id = t.bin_move_id where t.client_id = @cid", new { cid }, tx) is { } dup)
            return new { id = dup.Id, move_no = dup.No, repeated = true };
        var t = await conn.QuerySingleOrDefaultAsync<(int Id, string Status, int Item, decimal Qty, int? From, int? Receipt, string ItemCode)>("""
            select t.id, t.status, t.item_id, t.quantity, t.from_bin_id, t.receipt_id, i.code from wms_tasks t join items i on i.id = t.item_id
            where t.id = @taskId and t.company_id = @companyId and t.warehouse_id = @warehouseId for update of t
            """, new { taskId, companyId, warehouseId }, tx);
        if (t.Id == 0) throw new ErpException("Không tìm thấy việc cất hàng.", 404);
        if (t.Status != "open") throw new ErpException(t.Status == "waiting_qc" ? "Hàng đang chờ kiểm, chưa cất được." : "Việc này đã xong hoặc đã bỏ.", 409);
        if (quantity <= 0 || decimal.Round(quantity, 3) != quantity) throw new ErpException("Số lượng cất lớn hơn 0, tối đa 3 số lẻ.");
        if (quantity > t.Qty) throw new ErpException($"Số cất ({quantity:#,0.###}) lớn hơn số của việc ({t.Qty:#,0.###}).");
        var bin = await FindBinAsync(conn, tx, companyId, warehouseId, binCode);
        if (!bin.Active) throw new ErpException($"Vị trí {bin.Code} đã ngừng dùng.");
        if (bin.Id == t.From) throw new ErpException($"Hàng đang ở {bin.Code} — quét vị trí cất khác.");
        if (!WmsRules.PutawayZone(bin.ZoneKind))
            throw new ErpException($"Vị trí {bin.Code} thuộc khu {WmsRules.ZoneKinds[bin.ZoneKind!].ToLowerInvariant()} — chỉ cất vào khu cất trữ, soạn lẻ.");
        var receiptNo = t.Receipt is int rid ? await conn.ExecuteScalarAsync<string>("select receipt_no from wms_receipts where id = @rid", new { rid }, tx) : null;
        var move = await BinEndpoints.SaveMoveInTxAsync(conn, tx, companyId, userId, null, new BinMoveInput(null, Today(), warehouseId,
            $"Cất hàng{(receiptNo is null ? "" : $" phiếu nhận {receiptNo}")}", [new BinMoveLineInput(t.Item, t.From, bin.Id, quantity, null)]));
        if (quantity < t.Qty)
            await conn.ExecuteAsync("""
                insert into wms_tasks(company_id, warehouse_id, kind, status, receipt_id, item_id, quantity, from_bin_id, assigned_worker_id)
                select company_id, warehouse_id, kind, 'open', receipt_id, item_id, quantity - @quantity, from_bin_id, assigned_worker_id from wms_tasks where id = @taskId
                """, new { quantity, taskId }, tx);
        await conn.ExecuteAsync("""
            update wms_tasks set status = 'done', quantity = @quantity, bin_id = @bin, suggested_bin_id = @suggestedBinId, worker_id = @workerId, bin_move_id = @move,
                   done_at = now(), client_id = @clientId where id = @taskId
            """, new { quantity, bin = bin.Id, suggestedBinId, workerId, move = move.Id, clientId, taskId }, tx);
        return new { id = taskId, move_no = move.No, bin_code = bin.Code, off_suggestion = suggestedBinId is int sg && sg != bin.Id };
    }

    /// <summary>Số phiếu nhận hàng: NH + yyMM + số tự tăng.</summary>
    public static async Task<string> NextReceiptNoAsync(IDbConnection conn, IDbTransaction tx, int companyId, DateTime date)
    {
        for (var attempt = 0; attempt < 100; attempt++)
        {
            var seq = await conn.ExecuteScalarAsync<int>("""
                insert into voucher_sequences(company_id, voucher_type, period, last_no) values (@companyId, 'NH', @p, 1)
                on conflict (company_id, voucher_type, period) do update set last_no = voucher_sequences.last_no + 1 returning last_no
                """, new { companyId, p = date.ToString("yyMM") }, tx);
            var no = VoucherRules.FormatNumber("NH", date, seq);
            if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from wms_receipts where company_id = @companyId and receipt_no = @no)", new { companyId, no }, tx))
                return no;
        }
        throw new ErpException("Không cấp được số phiếu nhận hàng.");
    }

    public sealed record OrderLineRow(long Id, int LineNo, int ItemId, string ItemCode, string ItemName, string Unit, decimal Quantity, decimal UnitPrice, decimal DiscountRate,
        decimal DiscountAmount, decimal? VatRate, int? JobId, int? ExpenseItemId, int? WarehouseId, bool TrackLot, bool TrackExpiry, bool TrackSerial, string? Description, decimal Received);

    /// <summary>
    /// Dòng đơn mua nhận được ở kho: kho của dòng là kho này hoặc chưa ghi kho; đã nhận = chứng từ đã ghi sổ theo dòng đơn (trả lại giao bù tính âm)
    /// + hoá đơn mua nháp do phiếu nhận trên máy lập (chờ văn phòng). Phiếu nhận đang mở tính riêng ở <see cref="OpenReceiptQtyAsync"/>.
    /// </summary>
    public static async Task<List<OrderLineRow>> OrderLinesAsync(IDbConnection conn, IDbTransaction? tx, int companyId, int orderId, int warehouseId)
        => (await conn.QueryAsync<OrderLineRow>("""
            select ol.id as "Id", ol.line_no as "LineNo", ol.item_id as "ItemId", i.code as "ItemCode", i.name as "ItemName", i.unit as "Unit", ol.quantity as "Quantity",
                   ol.unit_price as "UnitPrice", ol.discount_rate as "DiscountRate", ol.discount_amount as "DiscountAmount", ol.vat_rate as "VatRate", ol.job_id as "JobId",
                   ol.expense_item_id as "ExpenseItemId", ol.warehouse_id as "WarehouseId", i.track_lot as "TrackLot", i.track_expiry as "TrackExpiry", i.track_serial as "TrackSerial",
                   ol.description as "Description",
                   coalesce((select sum(trade_order_qty(v.voucher_type, t.quantity)) from trade_lines t join vouchers v on v.id = t.voucher_id
                             where t.order_line_id = ol.id and t.delivery_line_id is null and (v.status = 'posted'
                                   or exists(select 1 from wms_receipts r where r.voucher_id = v.id and r.status = 'done'))), 0) as "Received"
            from orders o join order_lines ol on ol.order_id = o.id join items i on i.id = ol.item_id
            where o.id = @orderId and o.company_id = @companyId and o.kind = 'PO' and i.item_type <> 'service' and (ol.warehouse_id is null or ol.warehouse_id = @warehouseId)
            order by ol.line_no
            """, new { orderId, companyId, warehouseId }, tx)).ToList();

    /// <summary>Số đang nằm trên phiếu nhận đang mở (chưa lập chứng từ) theo mặt hàng, trừ phiếu <paramref name="exceptReceipt"/>.</summary>
    public static async Task<Dictionary<int, decimal>> OpenReceiptQtyAsync(IDbConnection conn, IDbTransaction? tx, int orderId, int warehouseId, int? exceptReceipt)
        => (await conn.QueryAsync<(int Item, decimal Qty)>("""
            select l.item_id, sum(l.quantity) from wms_receipts r join wms_receipt_lines l on l.receipt_id = r.id
            where r.order_id = @orderId and r.warehouse_id = @warehouseId and r.status = 'open' and r.id <> coalesce(@exceptReceipt, 0) group by 1
            """, new { orderId, warehouseId, exceptReceipt }, tx)).ToDictionary(x => x.Item, x => x.Qty);

    /// <summary>Mức nhận vượt số đặt cho phép (%): bật đối chiếu hoá đơn mua với đơn mua (154) thì theo dung sai số lượng, không thì 0.</summary>
    public static async Task<decimal> TolerancePercentAsync(IDbConnection conn, IDbTransaction? tx, int companyId)
    {
        var s = await SystemExtraEndpoints.SettingsAsync(conn, companyId);
        return s.InvoiceMatch ? s.MatchQtyPercent : 0;
    }

    private sealed record ReceiptHead(int Id, string No, int OrderId, int WarehouseId, int ReceivingBinId, string Status, long? VoucherId);
    /// <summary>Lớp có thuộc tính (không phải record theo hàm dựng): Dapper không khớp cột text[] với tham số string[] của hàm dựng.</summary>
    private sealed class ReceiptLine { public int Id { get; init; } public int ItemId { get; init; } public decimal Quantity { get; init; } public string? LotNo { get; init; } public DateTime? ExpiryDate { get; init; } public string[]? Serials { get; init; } }

    /// <summary>
    /// Nhận hàng xong: lập hoá đơn mua theo đơn mua — dòng chia vào dòng đơn theo thứ tự, giá / chiết khấu / thuế suất / vụ việc theo dòng đơn, vị trí = vị trí nhận.
    /// Đơn VND: đánh dấu hàng về trước, hoá đơn về sau (117) và ghi sổ ngay nếu không vướng quy trình duyệt / kiểm tra; ngoại tệ (hàng nhập khẩu kê theo tờ khai)
    /// hoặc không ghi sổ được: để nháp, ghi lý do cho văn phòng. Trả số chứng từ và đã ghi sổ hay chưa.
    /// </summary>
    public static async Task<object> FinishReceiptAsync(NpgsqlConnection conn, NpgsqlTransaction tx, TradeService trades, int companyId, int userId, int receiptId, int? workerId)
    {
        var r = await conn.QuerySingleOrDefaultAsync<ReceiptHead>("""
            select id as "Id", receipt_no as "No", order_id as "OrderId", warehouse_id as "WarehouseId", receiving_bin_id as "ReceivingBinId", status as "Status", voucher_id as "VoucherId"
            from wms_receipts where id = @receiptId and company_id = @companyId for update
            """, new { receiptId, companyId }, tx) ?? throw new ErpException("Không tìm thấy phiếu nhận hàng.", 404);
        if (r.Status == "done")
            return new { receipt_no = r.No, voucher_id = r.VoucherId, voucher_no = await conn.ExecuteScalarAsync<string?>("select voucher_no from vouchers where id = @VoucherId", new { r.VoucherId }, tx),
                posted = await conn.ExecuteScalarAsync<bool>("select coalesce((select status = 'posted' from vouchers where id = @VoucherId), false)", new { r.VoucherId }, tx), repeated = true };
        if (r.Status != "open") throw new ErpException("Phiếu nhận hàng đã huỷ.", 409);
        var lines = (await conn.QueryAsync<ReceiptLine>("""
            select id as "Id", item_id as "ItemId", quantity as "Quantity", lot_no as "LotNo", expiry_date::timestamp as "ExpiryDate", serials as "Serials"
            from wms_receipt_lines where receipt_id = @receiptId order by id
            """, new { receiptId }, tx)).ToList();
        if (lines.Count == 0) throw new ErpException("Phiếu chưa có dòng hàng nào.");
        var order = await conn.QuerySingleAsync<(string No, int Partner, string Currency, decimal Rate, int? Contract)>(
            "select order_no, partner_id, currency, exchange_rate, contract_id from orders where id = @OrderId", new { r.OrderId }, tx);
        var olines = await OrderLinesAsync(conn, tx, companyId, r.OrderId, r.WarehouseId);
        var received = olines.ToDictionary(l => l.Id, l => l.Received);
        var inputs = new List<TradeLineInput>();
        // Các lần quét cùng mặt hàng, lô, hạn dùng gộp thành một dòng chứng từ (theo thứ tự quét lần đầu).
        var merged = lines.GroupBy(l => (l.ItemId, Lot: l.LotNo?.ToUpperInvariant(), l.ExpiryDate))
            .Select(x => new ReceiptLine { Id = x.Min(l => l.Id), ItemId = x.Key.ItemId, Quantity = x.Sum(l => l.Quantity), LotNo = x.First().LotNo, ExpiryDate = x.Key.ExpiryDate,
                Serials = x.SelectMany(l => l.Serials ?? []).ToArray() })
            .OrderBy(l => l.Id).ToList();
        foreach (var l in merged)
        {
            var alloc = WmsRules.Allocate([.. olines.Select(o => new WmsOrderLine(o.Id, o.ItemId, o.Quantity, received[o.Id]))], l.ItemId, l.Quantity);
            var serials = (l.Serials ?? []).ToList();
            foreach (var (lineId, qty) in alloc)
            {
                received[lineId] += qty;
                var o = olines.First(x => x.Id == lineId);
                var take = serials.Count > 0 ? serials.Take((int)qty).ToList() : null;
                if (take is not null) serials = serials.Skip(take.Count).ToList();
                // Chiết khấu số tiền của dòng đơn chia theo số nhận.
                var discAmount = o.DiscountRate == 0 && o.DiscountAmount != 0 && o.Quantity != 0 ? decimal.Round(o.DiscountAmount * qty / o.Quantity, 2) : (decimal?)null;
                inputs.Add(new TradeLineInput(o.ItemId, r.WarehouseId, null, o.Description, qty, o.UnitPrice, o.DiscountRate == 0 ? null : o.DiscountRate, discAmount,
                    o.VatRate, null, o.JobId, o.Id, LotNo: l.LotNo, ExpiryDate: l.ExpiryDate, Serials: take, BinId: r.ReceivingBinId, ExpenseItemId: o.ExpenseItemId));
            }
        }
        var vnd = order.Currency == "VND";
        var today = Today();
        var input = new TradeInput("MH", null, today, today, order.Partner, null, null, null, $"Nhận hàng theo đơn {order.No} — phiếu nhận {r.No}", null, null, null, null, null,
            r.OrderId, 0, false, inputs, Currency: order.Currency, ExchangeRate: vnd ? null : order.Rate, ContractId: order.Contract, InvoiceLater: vnd);
        var voucherId = await trades.SaveCheckedInTxAsync(conn, tx, companyId, userId, null, input);
        string? error = vnd ? null : $"Đơn bằng {order.Currency}: hoá đơn mua để nháp — văn phòng nhập số hoá đơn / tờ khai, tỷ giá rồi ghi sổ.";
        if (error is null && await ApprovalEndpoints.BlockingRuleAsync(conn, tx, companyId, voucherId) is { } rule)
            error = $"Hoá đơn mua cần duyệt theo quy trình \"{rule}\" — văn phòng gửi duyệt rồi ghi sổ.";
        if (error is null)
        {
            await tx.SaveAsync("wms_post");
            try
            {
                await trades.SaveCheckedInTxAsync(conn, tx, companyId, userId, voucherId, input with { Post = true });
                await tx.ReleaseAsync("wms_post");
            }
            catch (Exception e) when (e is ErpException or PostgresException)
            {
                await tx.RollbackAsync("wms_post");
                error = $"Chưa ghi sổ được: {(e is ErpException ee ? ee.Message : "lỗi dữ liệu")} — văn phòng mở hoá đơn mua để xử lý.";
            }
        }
        await conn.ExecuteAsync("""
            update wms_receipts set status = 'done', done_at = now(), voucher_id = @voucherId, post_error = @error, worker_id = coalesce(@workerId, worker_id) where id = @receiptId
            """, new { voucherId, error, workerId, receiptId }, tx);
        var v = await conn.QuerySingleAsync<(string No, string Status)>("select voucher_no, status from vouchers where id = @voucherId", new { voucherId }, tx);
        await Audit.WriteAsync(conn, tx, companyId, userId, "finish", "wms_receipts", receiptId, $"{r.No}: {v.No}{(error is null ? " đã ghi sổ" : $" nháp — {error}")}");
        await SyncAsync(conn, tx, companyId, r.WarehouseId);
        return new { receipt_no = r.No, voucher_id = voucherId, voucher_no = v.No, posted = v.Status == "posted", post_error = error };
    }
}
