using System.Data;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Bổ sung ô cố định (đợt 3, 309): lập việc chuyển hàng từ khu cất trữ lên ô cố định (ô soạn) khi tồn dự kiến dưới mức tối thiểu (bổ sung tới mức tối đa) hoặc
/// ngay khi báo thiếu ở ô cố định. Xác nhận trên máy cầm tay lập phiếu điều chuyển vị trí (chỉ số lượng, không ghi sổ cái).
/// </summary>
public static class WmsReplStore
{
    private sealed record Fixed(int Id, int ItemId, string ItemCode, int BinId, decimal Min, decimal Max);

    /// <summary>
    /// Lập việc bổ sung cho các ô cố định của kho (lọc theo mặt hàng / ô). Ô cố định phải khai cả tối thiểu và tối đa. Tồn dự kiến = tồn ô − việc soạn đang mở lấy ở ô
    /// − <paramref name="shorted"/> (vừa báo thiếu ở ô) + việc bổ sung đang mở tới ô. Nguồn: ô khu cất trữ còn hàng (trừ phần giữ cho việc soạn / bổ sung đang mở),
    /// bỏ ô vừa báo thiếu khi bổ sung mặt hàng này (tới khi có hàng chuyển vào / ra ô đó hoặc ô được đếm lại). <paramref name="carry"/>: chuyển nguyên số của việc vừa báo thiếu
    /// sang ô khác (không xét lại mức). Trả mã mặt hàng cần bổ sung mà khu cất trữ hết hàng.
    /// </summary>
    public static async Task<List<string>> CheckAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int warehouseId, int? itemId = null, int? binId = null,
        decimal shorted = 0, bool force = false, (decimal Qty, string Reason)? carry = null)
    {
        if (!await conn.ExecuteScalarAsync<bool>("select wms from warehouses where id = @warehouseId", new { warehouseId }, tx)) return [];
        await conn.ExecuteAsync("select pg_advisory_xact_lock(hashtext('wmsr:' || @warehouseId::text))", new { warehouseId }, tx);
        var fixeds = (await conn.QueryAsync<Fixed>("""
            select f.id as "Id", f.item_id as "ItemId", i.code as "ItemCode", f.bin_id as "BinId", f.min_qty as "Min", f.max_qty as "Max"
            from wms_fixed_bins f join items i on i.id = f.item_id join warehouse_bins b on b.id = f.bin_id
            where f.company_id = @companyId and f.warehouse_id = @warehouseId and f.min_qty is not null and f.max_qty is not null and b.is_active
              and (@itemId::int is null or f.item_id = @itemId) and (@binId::int is null or f.bin_id = @binId)
            order by i.code
            """, new { companyId, warehouseId, itemId, binId }, tx)).ToList();
        if (fixeds.Count == 0) return [];
        var bins = await WmsStore.BinsAsync(conn, tx, companyId, warehouseId);
        var picks = (await conn.QueryAsync<(int Bin, int Item, decimal Qty)>("""
            select from_bin_id, item_id, sum(quantity) from wms_pick_tasks where warehouse_id = @warehouseId and status = 'open' and from_bin_id is not null group by 1, 2
            """, new { warehouseId }, tx)).ToDictionary(x => (x.Bin, x.Item), x => x.Qty);
        var open = (await conn.QueryAsync<(int From, int To, int Item, decimal Qty)>("""
            select from_bin_id, to_bin_id, item_id, quantity from wms_replenishments where warehouse_id = @warehouseId and status = 'open'
            """, new { warehouseId }, tx)).ToList();
        var outRepl = open.GroupBy(x => (x.From, x.Item)).ToDictionary(g => g.Key, g => g.Sum(x => x.Qty));
        var inRepl = open.GroupBy(x => (x.To, x.Item)).ToDictionary(g => g.Key, g => g.Sum(x => x.Qty));
        var missing = new List<string>();
        foreach (var f in fixeds)
        {
            var bin = bins.FirstOrDefault(b => b.Id == f.BinId);
            var mine = binId == f.BinId;
            var need = mine && carry is { } c ? c.Qty : WmsReplenish.Need(f.Min, f.Max, bin?.Items.GetValueOrDefault(f.ItemId) ?? 0, picks.GetValueOrDefault((f.BinId, f.ItemId)),
                inRepl.GetValueOrDefault((f.BinId, f.ItemId)), mine ? shorted : 0, mine && force);
            if (need <= 0) continue;
            var reserved = bins.ToDictionary(b => b.Id, b => picks.GetValueOrDefault((b.Id, f.ItemId)) + outRepl.GetValueOrDefault((b.Id, f.ItemId)));
            var exclude = (await conn.QueryAsync<int>("""
                select distinct r.from_bin_id from wms_replenishments r
                where r.warehouse_id = @warehouseId and r.item_id = @ItemId and r.status = 'short'
                  and not exists(select 1 from bin_moves m join bin_move_lines l on l.move_id = m.id
                                 where l.item_id = r.item_id and r.from_bin_id in (l.from_bin_id, l.to_bin_id) and m.created_at > r.done_at)
                  and not exists(select 1 from wms_count_bins c where c.bin_id = r.from_bin_id and c.done_at > r.done_at)
                """, new { warehouseId, f.ItemId }, tx)).ToHashSet();
            var sources = WmsReplenish.Sources(f.ItemId, need, bins, reserved, f.BinId, exclude);
            if (sources.Count == 0) { missing.Add(f.ItemCode); continue; }
            foreach (var (src, q) in sources)
            {
                await conn.ExecuteAsync("""
                    insert into wms_replenishments(company_id, warehouse_id, item_id, to_bin_id, from_bin_id, quantity, reason)
                    values (@companyId, @warehouseId, @ItemId, @to, @from, @q, @reason)
                    """, new { companyId, warehouseId, f.ItemId, to = f.BinId, from = src.Id, q, reason = mine && carry is { } cr ? cr.Reason : mine && force ? "short" : "min" }, tx);
                outRepl[(src.Id, f.ItemId)] = outRepl.GetValueOrDefault((src.Id, f.ItemId)) + q;
            }
        }
        return missing;
    }

    /// <summary>Sau khi lấy / báo thiếu ở một vị trí: vị trí là ô cố định của mặt hàng thì kiểm tra bổ sung ngay.</summary>
    public static async Task AfterPickAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int warehouseId, int itemId, int? binId, decimal shorted = 0)
    {
        if (binId is not int b) return;
        if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from wms_fixed_bins where warehouse_id = @warehouseId and item_id = @itemId and bin_id = @b)",
                new { warehouseId, itemId, b }, tx)) return;
        await CheckAsync(conn, tx, companyId, warehouseId, itemId, b, shorted, shorted > 0);
    }

    /// <summary>Danh sách việc bổ sung (mặc định đang mở) theo thứ tự đi của ô lấy; <paramref name="workerId"/>: chưa giao ai hoặc giao người này.</summary>
    public static async Task<IEnumerable<dynamic>> ListAsync(IDbConnection conn, IDbTransaction? tx, int companyId, int warehouseId, string? status, int? workerId,
        DateTime? from = null, DateTime? to = null)
        => await conn.QueryAsync("""
            select r.id, r.status, r.reason, r.item_id, i.code as item_code, i.name as item_name, i.unit, i.track_lot, r.quantity,
                   r.from_bin_id, fb.code as from_bin_code, fb.walk_seq as from_walk_seq, r.to_bin_id, tb.code as to_bin_code, r.bin_id, b.code as bin_code, r.lot_no,
                   r.assigned_worker_id, aw.name as assigned_worker_name, k.name as worker_name, r.created_at, r.done_at, r.note, m.move_no
            from wms_replenishments r join items i on i.id = r.item_id join warehouse_bins fb on fb.id = r.from_bin_id join warehouse_bins tb on tb.id = r.to_bin_id
            left join warehouse_bins b on b.id = r.bin_id left join shopfloor_workers aw on aw.id = r.assigned_worker_id left join shopfloor_workers k on k.id = r.worker_id
            left join bin_moves m on m.id = r.bin_move_id
            where r.company_id = @companyId and r.warehouse_id = @warehouseId and r.status = coalesce(@status, 'open')
              and (@workerId::int is null or r.assigned_worker_id is null or r.assigned_worker_id = @workerId)
              and (coalesce(@status, 'open') = 'open' or ((@from::date is null or r.done_at >= @from::date) and (@to::date is null or r.done_at < @to::date + 1)))
            order by case when coalesce(@status, 'open') = 'open' then 0 else 1 end, r.reason desc, fb.walk_seq nulls last, fb.code, r.id
            """, new { companyId, warehouseId, status = string.IsNullOrWhiteSpace(status) ? null : status, workerId, from, to }, tx);

    private sealed record Task1(int Id, int ItemId, string ItemCode, bool TrackLot, decimal Quantity, int FromBinId, int ToBinId, string ToBinCode, string Status, int WarehouseId, string Reason);

    private static async Task<Task1> LockAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int id, int? warehouseId)
        => await conn.QuerySingleOrDefaultAsync<Task1>("""
            select r.id as "Id", r.item_id as "ItemId", i.code as "ItemCode", i.track_lot as "TrackLot", r.quantity as "Quantity", r.from_bin_id as "FromBinId",
                   r.to_bin_id as "ToBinId", tb.code as "ToBinCode", r.status as "Status", r.warehouse_id as "WarehouseId", r.reason as "Reason"
            from wms_replenishments r join items i on i.id = r.item_id join warehouse_bins tb on tb.id = r.to_bin_id
            where r.id = @id and r.company_id = @companyId and (@warehouseId::int is null or r.warehouse_id = @warehouseId) for update of r
            """, new { id, companyId, warehouseId }, tx) ?? throw new ErpException("Không tìm thấy việc bổ sung.", 404);

    /// <summary>
    /// Xác nhận bổ sung: ô lấy ở khu cất trữ (khác gợi ý vẫn được), đúng mặt hàng, số ≤ số của việc, quét ô đích đúng ô cố định; mặt hàng theo dõi lô ghi lô đang chuyển.
    /// Lập phiếu điều chuyển vị trí. Chuyển một phần thì phần còn lại thành việc mới cùng ô lấy (không đủ hàng thì báo thiếu việc đó).
    /// </summary>
    public static async Task<object> ConfirmAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, int warehouseId, int id, string? fromCode, int itemId,
        string? lotNo, decimal quantity, string? toCode, int? workerId, Guid? clientId)
    {
        if (clientId is Guid cid && await conn.QuerySingleOrDefaultAsync<(int Id, string? No)?>(
                "select r.id, m.move_no from wms_replenishments r left join bin_moves m on m.id = r.bin_move_id where r.client_id = @cid", new { cid }, tx) is { } dup)
            return new { id = dup.Id, move_no = dup.No, repeated = true };
        var t = await LockAsync(conn, tx, companyId, id, warehouseId);
        if (t.Status != "open") throw new ErpException("Việc bổ sung này đã xong hoặc đã bỏ.", 409);
        if (itemId != t.ItemId) throw new ErpException($"Sai hàng — việc này chuyển {t.ItemCode}.");
        if (quantity <= 0 || decimal.Round(quantity, 3) != quantity) throw new ErpException("Số lượng chuyển lớn hơn 0, tối đa 3 số lẻ.");
        if (quantity > t.Quantity) throw new ErpException($"Số chuyển ({quantity:#,0.###}) lớn hơn số của việc ({t.Quantity:#,0.###}).");
        var from = await WmsStore.FindBinAsync(conn, tx, companyId, warehouseId, fromCode);
        if (!from.Active) throw new ErpException($"Vị trí {from.Code} đã ngừng dùng.");
        if (from.Id == t.ToBinId) throw new ErpException($"{from.Code} là ô cần bổ sung — quét ô lấy hàng ở khu cất trữ.");
        if (from.Id != t.FromBinId && !WmsReplenish.SourceZone(from.ZoneKind))
            throw new ErpException($"Vị trí {from.Code} thuộc khu {WmsRules.ZoneKinds[from.ZoneKind!].ToLowerInvariant()} — lấy hàng bổ sung ở khu cất trữ.");
        var to = await WmsStore.FindBinAsync(conn, tx, companyId, warehouseId, toCode);
        if (to.Id != t.ToBinId) throw new ErpException($"Sai ô đích — việc này bổ sung vào ô {t.ToBinCode}.");
        var lot = string.IsNullOrWhiteSpace(lotNo) ? null : lotNo.Trim();
        if (lot is { Length: > 60 }) throw new ErpException("Số lô tối đa 60 ký tự.");
        if (t.TrackLot && lot is null) throw new ErpException($"{t.ItemCode} theo dõi lô — nhập số lô đang chuyển.");
        if (!t.TrackLot) lot = null;
        var move = await BinEndpoints.SaveMoveInTxAsync(conn, tx, companyId, userId, null, new BinMoveInput(null, WmsStore.Today(), warehouseId,
            $"Bổ sung ô {t.ToBinCode}", [new BinMoveLineInput(t.ItemId, from.Id, t.ToBinId, quantity, lot is null ? null : $"Lô {lot}")]));
        await conn.ExecuteAsync("""
            update wms_replenishments set status = 'done', quantity = @quantity, bin_id = @bin, lot_no = @lot, worker_id = @workerId, bin_move_id = @move, done_at = now(), client_id = @clientId
            where id = @id
            """, new { quantity, bin = from.Id, lot, workerId, move = move.Id, clientId, id }, tx);
        if (quantity < t.Quantity)
            await conn.ExecuteAsync("""
                insert into wms_replenishments(company_id, warehouse_id, item_id, to_bin_id, from_bin_id, quantity, reason, assigned_worker_id)
                select company_id, warehouse_id, item_id, to_bin_id, from_bin_id, @rest, reason, assigned_worker_id from wms_replenishments where id = @id
                """, new { rest = t.Quantity - quantity, id }, tx);
        return new { id, move_no = move.No, bin_code = from.Code, off_bin = from.Id != t.FromBinId };
    }

    /// <summary>
    /// Báo thiếu khi bổ sung: ô lấy không có (đủ) hàng — việc ghi "thiếu", số của việc tìm ô khác trong khu cất trữ (bỏ ô này tới khi có hàng chuyển vào / ra hoặc được đếm lại);
    /// không còn ô nào thì thôi (tồn sổ sách sai: kiểm kê ô để xử lý chênh lệch).
    /// </summary>
    public static async Task<object> ShortAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int warehouseId, int id, string? note, int? workerId, Guid? clientId)
    {
        if (clientId is Guid cid && await conn.ExecuteScalarAsync<int?>("select id from wms_replenishments where client_id = @cid", new { cid }, tx) is int same)
            return new { id = same, repeated = true };
        var t = await LockAsync(conn, tx, companyId, id, warehouseId);
        if (t.Status != "open") throw new ErpException("Việc bổ sung này đã xong hoặc đã bỏ.", 409);
        var text = string.IsNullOrWhiteSpace(note) ? "Không đủ hàng ở vị trí" : note.Trim();
        if (text.Length > 300) throw new ErpException("Ghi chú tối đa 300 ký tự.");
        await conn.ExecuteAsync("update wms_replenishments set status = 'short', worker_id = @workerId, done_at = now(), note = @text, client_id = @clientId where id = @id",
            new { workerId, text, clientId, id }, tx);
        var missing = await CheckAsync(conn, tx, companyId, warehouseId, t.ItemId, t.ToBinId, carry: (t.Quantity, t.Reason));
        return new { id, reallocated = await conn.ExecuteScalarAsync<decimal>(
            "select coalesce(sum(quantity), 0) from wms_replenishments where to_bin_id = @ToBinId and item_id = @ItemId and status = 'open'", new { t.ToBinId, t.ItemId }, tx),
            no_stock = missing.Count > 0 };
    }

    /// <summary>Văn phòng bỏ việc bổ sung đang mở (ghi lý do). Lần kiểm tra sau còn dưới mức thì lập lại.</summary>
    public static async Task CancelAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, int id, string? note)
    {
        var t = await LockAsync(conn, tx, companyId, id, null);
        if (t.Status != "open") throw new ErpException("Chỉ bỏ được việc đang mở.", 409);
        var text = string.IsNullOrWhiteSpace(note) ? "Văn phòng bỏ việc" : note.Trim();
        if (text.Length > 300) throw new ErpException("Lý do tối đa 300 ký tự.");
        await conn.ExecuteAsync("update wms_replenishments set status = 'cancelled', done_at = now(), note = @text where id = @id", new { text, id }, tx);
        await Audit.WriteAsync(conn, tx, companyId, userId, "skip", "wms_replenishments", id, text);
    }

    /// <summary>Văn phòng huỷ việc bổ sung đã chuyển (chuyển nhầm): xoá phiếu điều chuyển vị trí, hàng về ô cũ, việc mở lại.</summary>
    public static async Task UndoAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, int id)
    {
        var t = await LockAsync(conn, tx, companyId, id, null);
        if (t.Status != "done") throw new ErpException("Chỉ huỷ được việc đã chuyển.", 409);
        var mid = await conn.ExecuteScalarAsync<int?>("select bin_move_id from wms_replenishments where id = @id", new { id }, tx);
        if (mid is int m)
        {
            var mv = await conn.QuerySingleAsync<(string No, DateTime Date)>("select move_no, move_date::timestamp from bin_moves where id = @m", new { m }, tx);
            await VoucherService.EnsurePeriodOpen(conn, tx, companyId, mv.Date);
            await conn.ExecuteAsync("update wms_replenishments set bin_move_id = null where id = @id; delete from bin_moves where id = @m", new { id, m }, tx);
            await BinEndpoints.EnsureBinBalancesAsync(conn, tx, companyId, [(t.ItemId, t.WarehouseId)]);
            await Audit.WriteAsync(conn, tx, companyId, userId, "delete", "bin_moves", m, $"{mv.No} (huỷ bổ sung ô)");
        }
        await conn.ExecuteAsync("""
            update wms_replenishments set status = 'open', bin_id = null, lot_no = null, worker_id = null, done_at = null, client_id = null, note = null where id = @id
            """, new { id }, tx);
    }
}
