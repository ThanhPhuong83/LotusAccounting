using System.Data;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <param name="OrderLineId">Dòng đơn bán (phiếu soạn đơn bán).</param>
/// <param name="ItemId">Mặt hàng (phiếu soạn điều chuyển / cấp vật tư sản xuất).</param>
/// <param name="LotNo">Lô khách yêu cầu: chỉ soạn lô này.</param>
public sealed record WmsPickLineInput(long? OrderLineId, int? ItemId, decimal Quantity, string? LotNo = null);
/// <param name="Kind">sale đơn bán, transfer lệnh điều chuyển giữa nhà máy, production lệnh sản xuất.</param>
/// <param name="Lines">Trống = mọi dòng còn phải soạn, đủ số.</param>
public sealed record WmsPickInput(int WarehouseId, string? Kind, int SourceId, int? AndonId = null, DateTime? DueDate = null, string? Note = null, List<WmsPickLineInput>? Lines = null);

/// <summary>
/// Soạn hàng của kho theo việc (308), phần dùng chung giữa văn phòng và máy cầm tay: số còn phải soạn theo nguồn (đơn bán, lệnh điều chuyển, lệnh sản xuất),
/// lập phiếu soạn và việc soạn (vị trí lấy, lô gợi ý), xác nhận lấy (điều chuyển vị trí về chờ giao), báo thiếu (tìm ô khác hoặc giao thiếu), đóng gói,
/// xác nhận giao (lập chứng từ xuất theo số thực soạn).
/// </summary>
public static class WmsPickStore
{
    public static readonly Dictionary<string, string> Kinds = new() { ["sale"] = "đơn bán", ["transfer"] = "lệnh điều chuyển", ["production"] = "lệnh sản xuất" };

    public sealed record PickWh(int Id, string Code, string Name, bool Wms, int? ShippingBinId, int? LineBinId, string ShipDoc);

    public static async Task<PickWh> WarehouseAsync(IDbConnection conn, IDbTransaction? tx, int companyId, int warehouseId)
        => await conn.QuerySingleOrDefaultAsync<PickWh>("""
            select id as "Id", code as "Code", name as "Name", wms as "Wms", wms_shipping_bin_id as "ShippingBinId", wms_line_bin_id as "LineBinId", wms_ship_doc as "ShipDoc"
            from warehouses where id = @warehouseId and company_id = @companyId
            """, new { companyId, warehouseId }, tx) ?? throw new ErpException("Không tìm thấy kho.", 404);

    private static string? Clean(string? s, int max, string label)
    {
        s = string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        return s?.Length > max ? throw new ErpException($"{label} tối đa {max} ký tự.") : s;
    }

    private static string LotKey(string? lot) => (lot ?? "").Trim().ToUpperInvariant();

    // ------------------------------------------------------------------ số còn phải soạn

    /// <summary>Dòng nguồn còn phải soạn. Key = dòng đơn bán, hoặc mặt hàng (điều chuyển, sản xuất).</summary>
    public sealed record SourceLine(long Key, long? OrderLineId, int ItemId, string ItemCode, string ItemName, string Unit, decimal Ordered, decimal Done, decimal Reserved)
    {
        public decimal Remaining => Math.Max(0, Ordered - Done - Reserved);
    }

    /// <summary>
    /// Số đang giữ cho phiếu soạn chưa xong: phiếu đang soạn / soạn xong chưa giao tính số cần soạn trừ phần giao thiếu; phiếu đã giao mà chứng từ còn nháp
    /// (đơn bán, sản xuất: số đã giao chỉ tính chứng từ đã ghi sổ) tính số thực soạn. Lệnh điều chuyển tính lần xuất cả khi phiếu chưa ghi sổ nên không cộng.
    /// </summary>
    private static async Task<Dictionary<long, decimal>> ReservedAsync(IDbConnection conn, IDbTransaction? tx, string kind, int sourceId, int? exceptPick)
    {
        var col = kind switch { "sale" => "order_id", "transfer" => "plant_transfer_id", _ => "production_order_id" };
        var key = kind == "sale" ? "pl.order_line_id" : "pl.item_id::bigint";
        return (await conn.QueryAsync<(long Key, decimal Qty)>($"""
            select {key}, sum(case when p.status in ('open', 'picked') then pl.quantity - pl.short_qty
                                   else (select coalesce(sum(t.quantity), 0) from wms_pick_tasks t where t.pick_line_id = pl.id and t.status = 'done') end)
            from wms_picks p join wms_pick_lines pl on pl.pick_id = p.id
            where p.{col} = @sourceId and p.id <> coalesce(@exceptPick, 0) and {key} is not null
              and (p.status in ('open', 'picked')
                   or (@draftCounts and p.status = 'shipped' and exists(select 1 from vouchers v where v.id = p.voucher_id and v.status <> 'posted')))
            group by 1
            """, new { sourceId, exceptPick, draftCounts = kind != "transfer" }, tx)).ToDictionary(x => x.Key, x => x.Qty);
    }

    public static async Task<List<SourceLine>> SourceLinesAsync(IDbConnection conn, IDbTransaction? tx, int companyId, string kind, int sourceId, int warehouseId, int? exceptPick = null)
    {
        var reserved = await ReservedAsync(conn, tx, kind, sourceId, exceptPick);
        List<(long Key, long? Ol, int Item, decimal Ordered, decimal Done)> rows;
        switch (kind)
        {
            case "sale":
                rows = (await conn.QueryAsync<(long, long?, int, decimal, decimal)>("""
                    select ol.id, ol.id, ol.item_id, ol.quantity,
                           coalesce((select sum(trade_order_qty(v.voucher_type, t.quantity)) from trade_lines t join vouchers v on v.id = t.voucher_id
                                     where t.order_line_id = ol.id and t.delivery_line_id is null and v.status = 'posted'), 0)
                    from orders o join order_lines ol on ol.order_id = o.id join items i on i.id = ol.item_id
                    where o.id = @sourceId and o.company_id = @companyId and o.kind = 'SO' and i.item_type <> 'service' and (ol.warehouse_id is null or ol.warehouse_id = @warehouseId)
                    order by ol.line_no
                    """, new { sourceId, companyId, warehouseId }, tx)).ToList();
                break;
            case "transfer":
                rows = (await PlantTransferEndpoints.QuantitiesAsync(conn, tx, [sourceId])).Select(q => ((long)q.ItemId, (long?)null, q.ItemId, q.Ordered, q.Ordered - q.ToShip)).ToList();
                break;
            case "production":
                rows = (await ProductionOrderEndpoints.MaterialsAsync(conn, tx, sourceId)).Where(m => m.ToIssue > 0 || m.Issued > 0)
                    .Select(m => ((long)m.MaterialId, (long?)null, m.MaterialId, m.ToIssue + Math.Max(0, m.Issued), Math.Max(0, m.Issued))).ToList();
                break;
            default: throw new ErpException("Nguồn soạn: đơn bán, lệnh điều chuyển hoặc lệnh sản xuất.");
        }
        var ids = rows.Select(r => r.Item).Distinct().ToArray();
        var items = (await conn.QueryAsync<(int Id, string Code, string Name, string Unit, string Type)>(
            "select id, code, name, unit, item_type from items where id = any(@ids)", new { ids }, tx)).ToDictionary(x => x.Id);
        return [.. rows.Where(r => items[r.Item].Type != "service")
            .Select(r => new SourceLine(r.Key, r.Ol, r.Item, items[r.Item].Code, items[r.Item].Name, items[r.Item].Unit, r.Ordered, r.Done, reserved.GetValueOrDefault(r.Key)))];
    }

    // ------------------------------------------------------------------ lập phiếu soạn

    public static async Task<(int Id, string No)> CreateAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, WmsPickInput i)
    {
        var kind = i.Kind is "sale" or "transfer" or "production" ? i.Kind : throw new ErpException("Nguồn soạn: đơn bán, lệnh điều chuyển hoặc lệnh sản xuất.");
        var wh = await WarehouseAsync(conn, tx, companyId, i.WarehouseId);
        if (!wh.Wms) throw new ErpException($"Kho {wh.Code} chưa bật quản lý theo việc.");
        var staging = (kind == "production" ? wh.LineBinId ?? wh.ShippingBinId : wh.ShippingBinId)
            ?? throw new ErpException($"Kho {wh.Code} chưa chọn vị trí chờ giao (Thiết lập kho theo việc → Kho).");
        var note = Clean(i.Note, 300, "Ghi chú");
        var due = i.DueDate?.Date;
        string sourceNo;
        switch (kind)
        {
            case "sale":
            {
                var o = await conn.QuerySingleOrDefaultAsync<(string No, string Kind, string Status, DateTime? Delivery)>(
                    "select order_no, kind, status, delivery_date::timestamp from orders where id = @SourceId and company_id = @companyId for update", new { i.SourceId, companyId }, tx);
                if (o.Kind != "SO") throw new ErpException("Không tìm thấy đơn bán.", 404);
                if (o.Status != "open") throw new ErpException($"Đơn bán {o.No} không còn đang thực hiện.");
                if (await ApprovalEndpoints.BlockingRuleAsync(conn, tx, companyId, orderId: i.SourceId) is { } rule) throw new ErpException($"Đơn bán {o.No} chưa được duyệt theo quy trình \"{rule}\".");
                due ??= o.Delivery;
                sourceNo = o.No;
                break;
            }
            case "transfer":
            {
                var t = await conn.QuerySingleOrDefaultAsync<(string No, string Status, int From, DateTime Ship)>(
                    "select transfer_no, status, from_warehouse_id, ship_date::timestamp from plant_transfers where id = @SourceId and company_id = @companyId for update", new { i.SourceId, companyId }, tx);
                if (t.No is null) throw new ErpException("Không tìm thấy lệnh điều chuyển.", 404);
                if (t.Status != "open") throw new ErpException($"Lệnh điều chuyển {t.No} không còn mở.");
                if (t.From != wh.Id) throw new ErpException($"Lệnh điều chuyển {t.No} không xuất từ kho {wh.Code}.");
                due ??= t.Ship;
                sourceNo = t.No;
                break;
            }
            default:
            {
                var p = await conn.QuerySingleOrDefaultAsync<(string No, string Status, int? Wh)>(
                    "select code, status, warehouse_id from production_orders where id = @SourceId and company_id = @companyId for update", new { i.SourceId, companyId }, tx);
                if (p.No is null) throw new ErpException("Không tìm thấy lệnh sản xuất.", 404);
                if (p.Status != "open") throw new ErpException($"Lệnh sản xuất {p.No} không còn mở.");
                if (p.Wh != wh.Id) throw new ErpException($"Kho vật tư của lệnh {p.No} không phải kho {wh.Code}.");
                sourceNo = p.No;
                break;
            }
        }
        if (i.AndonId is int aid)
        {
            if (kind != "production") throw new ErpException("Lời gọi vật tư của trạm chỉ gắn với phiếu soạn cấp vật tư sản xuất.");
            var a = await conn.QuerySingleOrDefaultAsync<(string Kind, DateTime? Done)>(
                "select kind, done_at from shopfloor_andon where id = @aid and company_id = @companyId for update", new { aid, companyId }, tx);
            if (a.Kind != "material") throw new ErpException("Không tìm thấy lời gọi vật tư.", 404);
            if (a.Done is not null) throw new ErpException("Lời gọi vật tư đã xong.", 409);
            await conn.ExecuteAsync("update shopfloor_andon set accepted_at = coalesce(accepted_at, now()), accepted_by = coalesce(accepted_by, @userId) where id = @aid", new { aid, userId }, tx);
        }
        var src = await SourceLinesAsync(conn, tx, companyId, kind, i.SourceId, wh.Id);
        var lines = new List<(SourceLine Src, decimal Qty, string? Lot)>();
        if (i.Lines is not { Count: > 0 })
            lines.AddRange(src.Where(s => s.Remaining > 0).Select(s => (s, s.Remaining, (string?)null)));
        else
        {
            foreach (var l in i.Lines.Where(l => l.Quantity != 0))
            {
                var key = kind == "sale" ? l.OrderLineId : l.ItemId;
                var s = src.FirstOrDefault(x => x.Key == key) ?? throw new ErpException($"Có dòng không thuộc {Kinds[kind]} {sourceNo} (hoặc không soạn ở kho này).");
                if (l.Quantity < 0 || decimal.Round(l.Quantity, 3) != l.Quantity) throw new ErpException($"{s.ItemCode}: số lượng lớn hơn 0, tối đa 3 số lẻ.");
                lines.Add((s, l.Quantity, Clean(l.LotNo, 60, "Số lô")));
            }
            foreach (var g in lines.GroupBy(l => l.Src.Key))
                if (g.Sum(x => x.Qty) > g.First().Src.Remaining)
                    throw new ErpException($"{g.First().Src.ItemCode}: soạn {g.Sum(x => x.Qty):#,0.###} vượt số còn phải soạn {g.First().Src.Remaining:#,0.###}.");
        }
        if (lines.Count == 0) throw new ErpException($"{char.ToUpper(Kinds[kind][0])}{Kinds[kind][1..]} {sourceNo} không còn hàng phải soạn ở kho {wh.Code}.");
        var no = await NextNoAsync(conn, tx, companyId, "PS", "wms_picks", "pick_no");
        var id = await conn.ExecuteScalarAsync<int>("""
            insert into wms_picks(company_id, warehouse_id, pick_no, kind, order_id, plant_transfer_id, production_order_id, andon_id, staging_bin_id, due_date, note, created_by)
            values (@companyId, @Id, @no, @kind, @order, @transfer, @production, @AndonId, @staging, @due::date, @note, @userId) returning id
            """, new { companyId, wh.Id, no, kind, order = kind == "sale" ? i.SourceId : (int?)null, transfer = kind == "transfer" ? i.SourceId : (int?)null,
                production = kind == "production" ? i.SourceId : (int?)null, i.AndonId, staging, due, note, userId }, tx);
        var alloc = await AllocatorAsync(conn, tx, companyId, wh.Id);
        for (var n = 0; n < lines.Count; n++)
        {
            var (s, qty, lot) = lines[n];
            var lineId = await conn.ExecuteScalarAsync<int>("""
                insert into wms_pick_lines(pick_id, line_no, order_line_id, item_id, quantity, lot_no) values (@id, @no, @OrderLineId, @ItemId, @qty, @lot) returning id
                """, new { id, no = n + 1, s.OrderLineId, s.ItemId, qty, lot }, tx);
            await AllocateAsync(conn, tx, companyId, wh.Id, id, lineId, s.ItemId, qty, lot, kind, alloc, new HashSet<int>());
        }
        await Audit.WriteAsync(conn, tx, companyId, userId, "create", "wms_picks", id, $"{no}: soạn {Kinds[kind]} {sourceNo}, {lines.Count} dòng");
        return (id, no);
    }

    // ------------------------------------------------------------------ gợi ý vị trí, lô

    /// <summary>Tồn vị trí của kho và phần đang giữ cho việc soạn đang mở (theo vị trí × mặt hàng) — dùng lần lượt khi lập nhiều việc.</summary>
    private sealed class Allocator
    {
        public required List<WmsBin> Bins { get; init; }
        public required Dictionary<(int Bin, int Item), decimal> Reserved { get; init; }
        public Dictionary<int, List<WmsLot>> Lots { get; } = [];
    }

    private static async Task<Allocator> AllocatorAsync(IDbConnection conn, IDbTransaction tx, int companyId, int warehouseId)
        => new()
        {
            Bins = await WmsStore.BinsAsync(conn, tx, companyId, warehouseId),
            // Giữ chỗ: việc soạn đang mở và việc bổ sung ô đang mở (309) lấy ở ô đó.
            Reserved = (await conn.QueryAsync<(int Bin, int Item, decimal Qty)>("""
                select bin, item, sum(q) from (
                    select from_bin_id as bin, item_id as item, quantity as q from wms_pick_tasks where warehouse_id = @warehouseId and status = 'open' and from_bin_id is not null
                    union all
                    select from_bin_id, item_id, quantity from wms_replenishments where warehouse_id = @warehouseId and status = 'open') x
                group by 1, 2
                """, new { warehouseId }, tx)).ToDictionary(x => (x.Bin, x.Item), x => x.Qty),
        };

    /// <summary>
    /// Lô theo dõi của mặt hàng còn ở kho (gộp theo số lô): số còn xuất được (lô hết hạn chỉ bỏ khi bán; lô đang thu hồi bỏ khi bán / cấp sản xuất), trừ lô đã soạn
    /// chưa giao (hoặc giao mà chứng từ còn nháp) và — khi <paramref name="withSuggestions"/> — lô đã gợi ý cho việc soạn đang mở.
    /// </summary>
    private static async Task<List<WmsLot>> LotsAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int warehouseId, int itemId, string kind, bool withSuggestions, int? exceptTask = null)
    {
        var rows = await LotStore.UsableAsync(conn, tx, companyId, itemId, WmsStore.Today(), warehouseId, skipExpired: kind == "sale", skipRecalled: kind != "transfer");
        var taken = (await conn.QueryAsync<(string Lot, decimal Qty)>("""
            select upper(coalesce(t.lot_no, t.suggested_lot, '')), sum(t.quantity) from wms_pick_tasks t join wms_picks p on p.id = t.pick_id
            where t.warehouse_id = @warehouseId and t.item_id = @itemId and t.id <> coalesce(@exceptTask, 0)
              and ((@withSuggestions and t.status = 'open' and t.suggested_lot is not null)
                   or (t.status = 'done' and (p.status in ('open', 'picked')
                       or (p.status = 'shipped' and exists(select 1 from vouchers v where v.id = p.voucher_id and v.status <> 'posted')))))
            group by 1
            """, new { warehouseId, itemId, exceptTask, withSuggestions }, tx)).ToDictionary(x => x.Lot, x => x.Qty);
        return [.. rows.GroupBy(r => LotKey(r.Lot.LotNo)).Select(g => new WmsLot(g.First().Lot.LotNo?.Trim() ?? "", g.Min(r => r.Lot.ExpiryDate), g.Min(r => r.Lot.VoucherDate),
            g.Sum(r => r.Available) - taken.GetValueOrDefault(g.Key)))];
    }

    /// <summary>
    /// Lập việc soạn cho <paramref name="qty"/> của một dòng: mặt hàng theo dõi lô — gợi ý lô (hạn dùng sớm trước, nhập trước; lô khách yêu cầu thì chỉ lô đó);
    /// mỗi phần chọn vị trí lấy (<see cref="WmsPicking.Bins"/>). Phần không tìm được ô: một việc không có vị trí (<paramref name="shortIfNone"/>: ghi giao thiếu thay vì lập việc).
    /// Trả số ghi giao thiếu.
    /// </summary>
    private static async Task<decimal> AllocateAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int warehouseId, int pickId, int lineId, int itemId, decimal qty,
        string? requiredLot, string kind, Allocator a, ISet<int> exclude, bool shortIfNone = false, int? fromShort = null)
    {
        var trackLot = await conn.ExecuteScalarAsync<bool>("select track_lot from items where id = @itemId", new { itemId }, tx);
        var parts = new List<(string? Lot, DateTime? Expiry, decimal Qty)>();
        if (trackLot)
        {
            if (!a.Lots.TryGetValue(itemId, out var lots)) a.Lots[itemId] = lots = await LotsAsync(conn, tx, companyId, warehouseId, itemId, kind, true);
            var pool = requiredLot is null ? lots : lots.Where(l => LotKey(l.LotNo) == LotKey(requiredLot)).ToList();
            var picked = WmsPicking.Lots(pool, qty, WmsStore.Today(), kind == "sale");
            foreach (var (lot, q) in picked)
            {
                parts.Add((lot.LotNo.Length == 0 ? null : lot.LotNo, lot.Expiry, q));
                var k = lots.FindIndex(l => l.LotNo == lot.LotNo);
                lots[k] = lots[k] with { Available = lots[k].Available - q };
            }
            var rest = qty - picked.Sum(p => p.Qty);
            if (rest > 0) parts.Add((requiredLot, null, rest));
        }
        else parts.Add((null, null, qty));
        var shortQty = 0m;
        foreach (var (lot, expiry, partQty) in parts)
        {
            var reserved = a.Reserved.Where(x => x.Key.Item == itemId).ToDictionary(x => x.Key.Bin, x => x.Value);
            var bins = WmsPicking.Bins(itemId, partQty, a.Bins, reserved, exclude);
            foreach (var (bin, q) in bins)
            {
                await InsertTaskAsync(conn, tx, companyId, warehouseId, pickId, lineId, itemId, q, bin.Id, lot, expiry, fromShort);
                a.Reserved[(bin.Id, itemId)] = a.Reserved.GetValueOrDefault((bin.Id, itemId)) + q;
            }
            var left = partQty - bins.Sum(b => b.Qty);
            if (left <= 0) continue;
            if (shortIfNone) shortQty += left;
            else await InsertTaskAsync(conn, tx, companyId, warehouseId, pickId, lineId, itemId, left, null, lot, expiry, fromShort);
        }
        if (shortQty > 0) await conn.ExecuteAsync("update wms_pick_lines set short_qty = short_qty + @shortQty where id = @lineId", new { shortQty, lineId }, tx);
        return shortQty;
    }

    private static Task InsertTaskAsync(IDbConnection conn, IDbTransaction tx, int companyId, int warehouseId, int pickId, int lineId, int itemId, decimal qty, int? bin, string? lot, DateTime? expiry,
        int? fromShort)
        => conn.ExecuteAsync("""
            insert into wms_pick_tasks(company_id, warehouse_id, pick_id, pick_line_id, item_id, quantity, from_bin_id, suggested_lot, suggested_expiry, from_short_id)
            values (@companyId, @warehouseId, @pickId, @lineId, @itemId, @qty, @bin, @lot, @expiry::date, @fromShort)
            """, new { companyId, warehouseId, pickId, lineId, itemId, qty, bin, lot, expiry, fromShort }, tx);

    /// <summary>Hết việc đang mở thì phiếu thành "soạn xong"; còn thì "đang soạn".</summary>
    private static Task RefreshStatusAsync(IDbConnection conn, IDbTransaction tx, int pickId)
        => conn.ExecuteAsync("""
            update wms_picks set status = case when exists(select 1 from wms_pick_tasks where pick_id = @pickId and status = 'open') then 'open' else 'picked' end
            where id = @pickId and status in ('open', 'picked')
            """, new { pickId }, tx);

    // ------------------------------------------------------------------ xác nhận lấy, báo thiếu

    private sealed record TaskRow(int Id, int PickId, int LineId, int WarehouseId, int ItemId, string ItemCode, decimal Quantity, int? FromBinId, string? SuggestedLot,
        string Status, string PickStatus, string PickNo, string Kind, int StagingBinId, string? LineLot, bool TrackLot, bool TrackSerial);

    private static async Task<TaskRow> LockTaskAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int warehouseId, int taskId)
    {
        var t = await conn.QuerySingleOrDefaultAsync<TaskRow>("""
            select t.id as "Id", t.pick_id as "PickId", t.pick_line_id as "LineId", t.warehouse_id as "WarehouseId", t.item_id as "ItemId", i.code as "ItemCode", t.quantity as "Quantity",
                   t.from_bin_id as "FromBinId", t.suggested_lot as "SuggestedLot", t.status as "Status", p.status as "PickStatus", p.pick_no as "PickNo", p.kind as "Kind",
                   p.staging_bin_id as "StagingBinId", l.lot_no as "LineLot", i.track_lot as "TrackLot", i.track_serial as "TrackSerial"
            from wms_pick_tasks t join wms_picks p on p.id = t.pick_id join wms_pick_lines l on l.id = t.pick_line_id join items i on i.id = t.item_id
            where t.id = @taskId and t.company_id = @companyId and t.warehouse_id = @warehouseId for update of t, p
            """, new { taskId, companyId, warehouseId }, tx) ?? throw new ErpException("Không tìm thấy việc soạn.", 404);
        if (t.PickStatus is "shipped" or "cancelled") throw new ErpException($"Phiếu soạn {t.PickNo} đã {(t.PickStatus == "shipped" ? "giao" : "huỷ")}.", 409);
        return t;
    }

    /// <summary>
    /// Xác nhận lấy một việc soạn: vị trí quét thuộc khu được lấy (khác gợi ý vẫn được); việc không có vị trí thì bỏ trống = hàng chưa xếp vị trí. Mặt hàng đúng việc;
    /// mặt hàng theo dõi lô phải nhập lô còn đủ ở kho (lô khách yêu cầu thì đúng lô đó); theo dõi serial thì quét đủ serial. Lập phiếu điều chuyển vị trí về vị trí chờ giao
    /// của phiếu soạn; lấy một phần thì phần còn lại thành việc mới cùng vị trí.
    /// </summary>
    public static async Task<object> ConfirmAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, int warehouseId, int taskId, string? binCode, int itemId,
        string? lotNo, decimal quantity, List<string>? serials, int? workerId, Guid? clientId)
    {
        if (clientId is Guid cid && await conn.QuerySingleOrDefaultAsync<(int Id, string? No)?>(
                "select t.id, m.move_no from wms_pick_tasks t left join bin_moves m on m.id = t.bin_move_id where t.client_id = @cid", new { cid }, tx) is { } dup)
            return new { id = dup.Id, move_no = dup.No, repeated = true };
        var t = await LockTaskAsync(conn, tx, companyId, warehouseId, taskId);
        if (t.Status != "open") throw new ErpException("Việc soạn này đã xong hoặc đã báo thiếu.", 409);
        if (itemId != t.ItemId) throw new ErpException($"Sai hàng — việc này lấy {t.ItemCode}.");
        if (quantity <= 0 || decimal.Round(quantity, 3) != quantity) throw new ErpException("Số lượng lấy lớn hơn 0, tối đa 3 số lẻ.");
        if (quantity > t.Quantity) throw new ErpException($"Số lấy ({quantity:#,0.###}) lớn hơn số của việc ({t.Quantity:#,0.###}).");
        int? fromBin = null;
        string? fromCode = null;
        if (!string.IsNullOrWhiteSpace(binCode))
        {
            var bin = await WmsStore.FindBinAsync(conn, tx, companyId, warehouseId, binCode);
            if (!bin.Active) throw new ErpException($"Vị trí {bin.Code} đã ngừng dùng.");
            if (bin.Id == t.StagingBinId) throw new ErpException($"{bin.Code} là vị trí chờ giao — quét vị trí lấy hàng.");
            if (!WmsPicking.PickZone(bin.ZoneKind))
                throw new ErpException($"Vị trí {bin.Code} thuộc khu {WmsRules.ZoneKinds[bin.ZoneKind!].ToLowerInvariant()} — chỉ lấy ở khu cất trữ, soạn lẻ.");
            (fromBin, fromCode) = (bin.Id, bin.Code);
        }
        else if (t.FromBinId is not null) throw new ErpException("Quét mã vị trí lấy hàng.");
        // Lô
        string? lot = null;
        DateTime? expiry = null;
        if (t.TrackLot)
        {
            lot = Clean(lotNo, 60, "Số lô");
            if (t.LineLot is not null && LotKey(lot) != LotKey(t.LineLot)) throw new ErpException($"Khách yêu cầu lô {t.LineLot} — lấy đúng lô này.");
            var lots = await LotsAsync(conn, tx, companyId, warehouseId, t.ItemId, t.Kind, false);
            var hit = lots.FirstOrDefault(l => LotKey(l.LotNo) == LotKey(lot));
            if (hit is null)
                throw new ErpException(lot is null ? $"{t.ItemCode} theo dõi lô — nhập số lô." : $"Lô {lot} của {t.ItemCode} không còn ở kho (hoặc đã hết hạn / đang thu hồi / chờ kiểm).");
            if (hit.Available < quantity) throw new ErpException($"Lô {lot} chỉ còn {Math.Max(0, hit.Available):#,0.###} chưa soạn.");
            lot = hit.LotNo.Length == 0 ? null : hit.LotNo;
            expiry = hit.Expiry;
        }
        // Serial
        var ser = (serials ?? []).Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
        if (t.TrackSerial)
        {
            if (quantity != decimal.Truncate(quantity) || ser.Count != (int)quantity) throw new ErpException($"{t.ItemCode} theo dõi serial: quét đủ {quantity:#,0.###} serial (đang có {ser.Count}).");
            if (ser.Distinct(StringComparer.OrdinalIgnoreCase).Count() != ser.Count) throw new ErpException("Serial bị trùng.");
            var known = (await conn.QueryAsync<string>("select upper(serial_no) from serials where company_id = @companyId and item_id = @ItemId and upper(serial_no) = any(@u)",
                new { companyId, t.ItemId, u = ser.Select(s => s.ToUpperInvariant()).ToArray() }, tx)).ToHashSet();
            if (ser.FirstOrDefault(s => !known.Contains(s.ToUpperInvariant())) is { } unknown) throw new ErpException($"Serial {unknown} không có trong danh mục serial của {t.ItemCode}.");
            if (await conn.ExecuteScalarAsync<string?>("""
                    select s from unnest(@ser::text[]) s where exists(select 1 from wms_pick_tasks x join wms_picks p on p.id = x.pick_id
                        where x.item_id = @ItemId and x.status = 'done' and p.status in ('open', 'picked') and upper(s) = any(select upper(y) from unnest(x.serials) y)) limit 1
                    """, new { ser = ser.ToArray(), t.ItemId }, tx) is { } dupSerial)
                throw new ErpException($"Serial {dupSerial} đã soạn ở phiếu khác chưa giao.");
        }
        else if (ser.Count > 0) throw new ErpException($"{t.ItemCode} không theo dõi serial.");
        var move = await BinEndpoints.SaveMoveInTxAsync(conn, tx, companyId, userId, null, new BinMoveInput(null, WmsStore.Today(), warehouseId,
            $"Soạn hàng phiếu {t.PickNo}", [new BinMoveLineInput(t.ItemId, fromBin, t.StagingBinId, quantity, lot is null ? null : $"Lô {lot}")]));
        if (quantity < t.Quantity)
            await conn.ExecuteAsync("""
                insert into wms_pick_tasks(company_id, warehouse_id, pick_id, pick_line_id, item_id, quantity, from_bin_id, suggested_lot, suggested_expiry, from_short_id)
                select company_id, warehouse_id, pick_id, pick_line_id, item_id, quantity - @quantity, from_bin_id, suggested_lot, suggested_expiry, from_short_id from wms_pick_tasks where id = @taskId
                """, new { quantity, taskId }, tx);
        await conn.ExecuteAsync("""
            update wms_pick_tasks set status = 'done', quantity = @quantity, bin_id = @fromBin, lot_no = @lot, expiry_date = @expiry::date, serials = @serials, worker_id = @workerId,
                   bin_move_id = @move, done_at = now(), client_id = @clientId where id = @taskId
            """, new { quantity, fromBin, lot, expiry, serials = ser.Count == 0 ? null : ser.ToArray(), workerId, move = move.Id, clientId, taskId }, tx);
        await RefreshStatusAsync(conn, tx, t.PickId);
        await WmsReplStore.AfterPickAsync(conn, tx, companyId, warehouseId, t.ItemId, fromBin);
        return new { id = taskId, move_no = move.No, bin_code = fromCode, lot_no = lot, off_bin = t.FromBinId is int fb && fb != fromBin,
            off_lot = t.SuggestedLot is not null && LotKey(t.SuggestedLot) != LotKey(lot) };
    }

    /// <summary>
    /// Báo thiếu: ở vị trí của việc không còn (đủ) hàng — việc ghi "thiếu", phần còn lại tìm ô khác (bỏ các ô đã báo thiếu của dòng này); không còn ô nào thì ghi giao thiếu.
    /// Lấy được một phần thì xác nhận phần đó trước rồi mới báo thiếu.
    /// </summary>
    public static async Task<object> ShortAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int warehouseId, int taskId, string? note, int? workerId, Guid? clientId)
    {
        if (clientId is Guid cid && await conn.ExecuteScalarAsync<int?>("select id from wms_pick_tasks where client_id = @cid", new { cid }, tx) is int same)
            return new { id = same, repeated = true };
        var t = await LockTaskAsync(conn, tx, companyId, warehouseId, taskId);
        if (t.Status != "open") throw new ErpException("Việc soạn này đã xong hoặc đã báo thiếu.", 409);
        await conn.ExecuteAsync("""
            update wms_pick_tasks set status = 'short', worker_id = @workerId, done_at = now(), note = @note, client_id = @clientId where id = @taskId
            """, new { workerId, note = Clean(note, 300, "Ghi chú") ?? "Không đủ hàng ở vị trí", clientId, taskId }, tx);
        var exclude = (await conn.QueryAsync<int>("select from_bin_id from wms_pick_tasks where pick_line_id = @LineId and status = 'short' and from_bin_id is not null",
            new { t.LineId }, tx)).ToHashSet();
        var shortQty = t.FromBinId is null
            ? await ShortLineAsync(conn, tx, t.LineId, t.Quantity)
            : await AllocateAsync(conn, tx, companyId, warehouseId, t.PickId, t.LineId, t.ItemId, t.Quantity, t.LineLot, t.Kind, await AllocatorAsync(conn, tx, companyId, warehouseId),
                exclude, shortIfNone: true, fromShort: taskId);
        await RefreshStatusAsync(conn, tx, t.PickId);
        // Báo thiếu ở ô cố định: lập việc bổ sung ngay (309).
        await WmsReplStore.AfterPickAsync(conn, tx, companyId, warehouseId, t.ItemId, t.FromBinId, t.Quantity);
        return new { id = taskId, short_qty = shortQty, reallocated = t.Quantity - shortQty };
    }

    private static async Task<decimal> ShortLineAsync(IDbConnection conn, IDbTransaction tx, int lineId, decimal qty)
    {
        await conn.ExecuteAsync("update wms_pick_lines set short_qty = short_qty + @qty where id = @lineId", new { qty, lineId }, tx);
        return qty;
    }

    /// <summary>Văn phòng huỷ một việc đã lấy (phiếu chưa giao): xoá phiếu điều chuyển vị trí, hàng về chỗ cũ, việc mở lại.</summary>
    public static async Task UndoTaskAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, int taskId)
    {
        var t = await conn.QuerySingleOrDefaultAsync<(int Id, int Pick, string Status, int? Move, int Wh, int Item, string PickStatus, decimal Qty, int LineId, int? From)>("""
            select t.id, t.pick_id, t.status, t.bin_move_id, t.warehouse_id, t.item_id, p.status, t.quantity, t.pick_line_id, t.from_bin_id
            from wms_pick_tasks t join wms_picks p on p.id = t.pick_id where t.id = @taskId and t.company_id = @companyId for update of t, p
            """, new { taskId, companyId }, tx);
        if (t.Id == 0) throw new ErpException("Không tìm thấy việc soạn.", 404);
        if (t.PickStatus is not ("open" or "picked")) throw new ErpException("Phiếu soạn đã giao hoặc đã huỷ.", 409);
        if (t.Status == "short")
        {
            // Báo thiếu nhầm: bỏ các việc lập lại từ lần báo này (chưa lấy) và phần ghi giao thiếu của nó, rồi mở lại việc.
            var again = (await conn.QueryAsync<(int Id, string Status, decimal Qty)>("select id, status, quantity from wms_pick_tasks where from_short_id = @taskId", new { taskId }, tx)).ToList();
            if (again.Any(a => a.Status != "open")) throw new ErpException("Đã lấy hoặc báo thiếu theo việc lập lại sau lần báo thiếu này — huỷ các việc đó trước.", 409);
            await conn.ExecuteAsync("delete from wms_pick_tasks where from_short_id = @taskId", new { taskId }, tx);
            await conn.ExecuteAsync("update wms_pick_lines set short_qty = greatest(0, short_qty - @back) where id = @LineId", new { back = t.Qty - again.Sum(a => a.Qty), t.LineId }, tx);
        }
        else if (t.Status == "done")
        {
            if (await conn.ExecuteScalarAsync<bool>("""
                    select exists(select 1 from wms_package_lines pl join wms_packages k on k.id = pl.package_id where k.pick_id = @Pick and pl.item_id = @Item)
                    """, new { t.Pick, t.Item }, tx))
                throw new ErpException("Hàng đã đóng thùng — bỏ khỏi thùng trước.", 409);
            if (t.Move is int mid)
            {
                var m = await conn.QuerySingleAsync<(string No, DateTime Date)>("select move_no, move_date::timestamp from bin_moves where id = @mid", new { mid }, tx);
                await VoucherService.EnsurePeriodOpen(conn, tx, companyId, m.Date);
                await conn.ExecuteAsync("update wms_pick_tasks set bin_move_id = null where id = @taskId; delete from bin_moves where id = @mid", new { taskId, mid }, tx);
                await BinEndpoints.EnsureBinBalancesAsync(conn, tx, companyId, [(t.Item, t.Wh)]);
                await Audit.WriteAsync(conn, tx, companyId, userId, "delete", "bin_moves", mid, $"{m.No} (huỷ soạn hàng)");
            }
        }
        else throw new ErpException("Việc này chưa lấy.", 409);
        await conn.ExecuteAsync("""
            update wms_pick_tasks set status = 'open', bin_id = null, lot_no = null, expiry_date = null, serials = null, worker_id = null, done_at = null, client_id = null, note = null
            where id = @taskId
            """, new { taskId }, tx);
        await RefreshStatusAsync(conn, tx, t.Pick);
    }

    /// <summary>Huỷ phiếu soạn chưa lấy được gì (đã lấy thì huỷ từng việc trước — hàng về chỗ cũ).</summary>
    public static async Task CancelAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, int pickId)
    {
        var p = await conn.QuerySingleOrDefaultAsync<(string No, string Status, int? Wave)>("select pick_no, status, wave_id from wms_picks where id = @pickId and company_id = @companyId for update",
            new { pickId, companyId }, tx);
        if (p.No is null) throw new ErpException("Không tìm thấy phiếu soạn.", 404);
        if (p.Status is not ("open" or "picked")) throw new ErpException("Phiếu soạn đã giao hoặc đã huỷ.", 409);
        if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from wms_pick_tasks where pick_id = @pickId and status = 'done')", new { pickId }, tx))
            throw new ErpException("Phiếu đã lấy hàng về chờ giao — huỷ các việc đã lấy trước (hàng về chỗ cũ) rồi mới huỷ phiếu.", 409);
        await conn.ExecuteAsync("""
            update wms_pick_tasks set status = 'cancelled' where pick_id = @pickId and status = 'open';
            delete from wms_packages where pick_id = @pickId;
            update wms_picks set status = 'cancelled' where id = @pickId
            """, new { pickId }, tx);
        if (p.Wave is int w) await RefreshWaveAsync(conn, tx, w);
        await Audit.WriteAsync(conn, tx, companyId, userId, "cancel", "wms_picks", pickId, p.No);
    }

    private static Task RefreshWaveAsync(IDbConnection conn, IDbTransaction tx, int waveId)
        => conn.ExecuteAsync("""
            update wms_waves set status = case when exists(select 1 from wms_picks where wave_id = @waveId and status = 'shipped') then 'done' else 'cancelled' end
            where id = @waveId and status = 'open' and not exists(select 1 from wms_picks where wave_id = @waveId and status in ('open', 'picked'))
            """, new { waveId }, tx);

    // ------------------------------------------------------------------ đóng gói

    public static async Task<object> NewPackageAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int warehouseId, int pickId, Guid clientId)
    {
        if (await conn.ExecuteScalarAsync<int?>("select id from wms_packages where client_id = @clientId", new { clientId }, tx) is int same)
            return new { id = same, package_no = await conn.ExecuteScalarAsync<int>("select package_no from wms_packages where id = @same", new { same }, tx), repeated = true };
        var st = await conn.ExecuteScalarAsync<string?>("select status from wms_picks where id = @pickId and company_id = @companyId and warehouse_id = @warehouseId for update",
            new { pickId, companyId, warehouseId }, tx) ?? throw new ErpException("Không tìm thấy phiếu soạn.", 404);
        if (st is not ("open" or "picked")) throw new ErpException("Phiếu soạn đã giao hoặc đã huỷ.", 409);
        var no = await conn.ExecuteScalarAsync<int>("select coalesce(max(package_no), 0) + 1 from wms_packages where pick_id = @pickId", new { pickId }, tx);
        var id = await conn.ExecuteScalarAsync<int>("insert into wms_packages(pick_id, package_no, client_id) values (@pickId, @no, @clientId) returning id", new { pickId, no, clientId }, tx);
        return new { id, package_no = no };
    }

    /// <summary>Cho hàng đã soạn vào thùng: theo mặt hàng × lô, tổng đã đóng không quá số đã lấy.</summary>
    public static async Task PackAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int warehouseId, int packageId, int itemId, string? lotNo, decimal quantity, int? workerId, Guid clientId)
    {
        if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from wms_package_lines where client_id = @clientId)", new { clientId }, tx)) return;
        var k = await conn.QuerySingleOrDefaultAsync<(int Pick, string Status)>("""
            select p.id, p.status from wms_packages k join wms_picks p on p.id = k.pick_id where k.id = @packageId and p.company_id = @companyId and p.warehouse_id = @warehouseId for update of p
            """, new { packageId, companyId, warehouseId }, tx);
        if (k.Pick == 0) throw new ErpException("Không tìm thấy thùng.", 404);
        if (k.Status is not ("open" or "picked")) throw new ErpException("Phiếu soạn đã giao hoặc đã huỷ.", 409);
        if (quantity <= 0 || decimal.Round(quantity, 3) != quantity) throw new ErpException("Số lượng lớn hơn 0, tối đa 3 số lẻ.");
        var lot = Clean(lotNo, 60, "Số lô");
        var picked = await conn.ExecuteScalarAsync<decimal>("""
            select coalesce(sum(quantity), 0) from wms_pick_tasks where pick_id = @Pick and item_id = @itemId and status = 'done' and upper(coalesce(lot_no, '')) = upper(coalesce(@lot, ''))
            """, new { k.Pick, itemId, lot }, tx);
        var packed = await conn.ExecuteScalarAsync<decimal>("""
            select coalesce(sum(l.quantity), 0) from wms_package_lines l join wms_packages p on p.id = l.package_id
            where p.pick_id = @Pick and l.item_id = @itemId and upper(coalesce(l.lot_no, '')) = upper(coalesce(@lot, ''))
            """, new { k.Pick, itemId, lot }, tx);
        if (packed + quantity > picked)
            throw new ErpException(picked == 0 ? $"Hàng{(lot is null ? "" : $" lô {lot}")} chưa soạn ở phiếu này." : $"Đã soạn {picked:#,0.###}, đã đóng {packed:#,0.###} — chỉ đóng thêm được {picked - packed:#,0.###}.");
        lot = lot is null ? null : await conn.ExecuteScalarAsync<string?>(
            "select lot_no from wms_pick_tasks where pick_id = @Pick and item_id = @itemId and status = 'done' and upper(lot_no) = upper(@lot) limit 1", new { k.Pick, itemId, lot }, tx);
        await conn.ExecuteAsync("""
            insert into wms_package_lines(package_id, item_id, lot_no, quantity, worker_id, client_id) values (@packageId, @itemId, @lot, @quantity, @workerId, @clientId)
            """, new { packageId, itemId, lot, quantity, workerId, clientId }, tx);
    }

    public static async Task RemovePackageAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int warehouseId, int packageId)
    {
        if (await conn.ExecuteAsync("""
                delete from wms_packages k using wms_picks p where k.id = @packageId and p.id = k.pick_id and p.company_id = @companyId and p.warehouse_id = @warehouseId
                  and p.status in ('open', 'picked')
                """, new { packageId, companyId, warehouseId }, tx) == 0)
            throw new ErpException("Không bỏ được thùng (phiếu đã giao hoặc thùng không còn).", 409);
    }

    // ------------------------------------------------------------------ xác nhận giao

    private sealed class DoneTask
    {
        public int LineId { get; init; }
        public long? OrderLineId { get; init; }
        public int ItemId { get; init; }
        public decimal Quantity { get; init; }
        public string? LotNo { get; init; }
        public string[]? Serials { get; init; }
    }

    private sealed record ShipHead(int Id, string No, string Kind, string Status, int WarehouseId, int StagingBinId, int? OrderId, int? TransferId, int? ProductionId, int? AndonId,
        int? WaveId, long? VoucherId);

    /// <summary>
    /// Xác nhận giao phiếu đã soạn xong: lập chứng từ xuất theo số thực soạn, lấy từ vị trí chờ giao, lô theo lô đã lấy (lô không theo dõi: tự chọn như lập tay).
    /// Đơn bán — kho chọn "hoá đơn": hoá đơn bán nháp (văn phòng ghi sổ, phát hành hoá đơn điện tử như hiện nay); "phiếu giao hàng": phiếu xuất giao hàng (Nợ 157).
    /// Lệnh sản xuất: phiếu xuất kho Nợ 621 theo lệnh (trạm thấy đã cấp khi ghi sổ; lời gọi vật tư của trạm xong). Lệnh điều chuyển: phiếu chuyển sang kho hàng đi đường
    /// + một lần xuất của lệnh. Phiếu xuất / chuyển kho ghi sổ ngay khi <paramref name="canPost"/> và không vướng quy trình duyệt / kiểm tra; không thì để nháp, ghi lý do.
    /// Giao thiếu: phần chưa soạn để lại trên nguồn (soạn tiếp ở phiếu sau).
    /// </summary>
    public static async Task<object> ShipAsync(NpgsqlConnection conn, NpgsqlTransaction tx, TradeService trades, int companyId, int userId, int pickId, bool canPost, Guid? clientId)
    {
        if (clientId is Guid cid && await conn.ExecuteScalarAsync<int?>("select id from wms_picks where ship_client_id = @cid", new { cid }, tx) is int same) pickId = same;
        var p = await conn.QuerySingleOrDefaultAsync<ShipHead>("""
            select id as "Id", pick_no as "No", kind as "Kind", status as "Status", warehouse_id as "WarehouseId", staging_bin_id as "StagingBinId", order_id as "OrderId",
                   plant_transfer_id as "TransferId", production_order_id as "ProductionId", andon_id as "AndonId", wave_id as "WaveId", voucher_id as "VoucherId"
            from wms_picks where id = @pickId and company_id = @companyId for update
            """, new { pickId, companyId }, tx) ?? throw new ErpException("Không tìm thấy phiếu soạn.", 404);
        if (p.Status == "shipped") return await ShipResultAsync(conn, tx, p.Id, true);
        if (p.Status == "cancelled") throw new ErpException("Phiếu soạn đã huỷ.", 409);
        if (p.Status != "picked") throw new ErpException("Còn việc soạn chưa xong — lấy hoặc báo thiếu hết rồi mới giao.", 409);
        var done = (await conn.QueryAsync<DoneTask>("""
            select t.pick_line_id as "LineId", l.order_line_id as "OrderLineId", t.item_id as "ItemId", t.quantity as "Quantity", t.lot_no as "LotNo", t.serials as "Serials"
            from wms_pick_tasks t join wms_pick_lines l on l.id = t.pick_line_id where t.pick_id = @pickId and t.status = 'done' order by l.line_no, t.id
            """, new { pickId }, tx)).ToList();
        if (done.Count == 0) throw new ErpException("Phiếu chưa lấy được hàng nào — huỷ phiếu soạn thay vì giao.", 409);
        // Khoá nguồn, kiểm lại số còn phải giao (có thể đã giao tay trong lúc soạn).
        var (sourceId, lockSql) = p.Kind switch
        {
            "sale" => (p.OrderId!.Value, "select status from orders where id = @sourceId for update"),
            "transfer" => (p.TransferId!.Value, "select status from plant_transfers where id = @sourceId for update"),
            _ => (p.ProductionId!.Value, "select status from production_orders where id = @sourceId for update"),
        };
        if (await conn.ExecuteScalarAsync<string>(lockSql, new { sourceId }, tx) != "open") throw new ErpException($"{char.ToUpper(Kinds[p.Kind][0])}{Kinds[p.Kind][1..]} không còn mở — không giao được.", 409);
        var src = (await SourceLinesAsync(conn, tx, companyId, p.Kind, sourceId, p.WarehouseId, exceptPick: pickId)).ToDictionary(s => s.Key);
        foreach (var g in done.GroupBy(d => p.Kind == "sale" ? d.OrderLineId ?? 0 : d.ItemId))
        {
            var qty = g.Sum(d => d.Quantity);
            if (!src.TryGetValue(g.Key, out var s)) throw new ErpException("Dòng nguồn của phiếu soạn không còn (đơn / lệnh đã sửa) — huỷ các việc đã lấy rồi soạn lại.", 409);
            if (qty > s.Remaining) throw new ErpException($"{s.ItemCode}: đã soạn {qty:#,0.###} nhưng nguồn chỉ còn {s.Remaining:#,0.###} phải giao (đã giao ở chứng từ khác?) — huỷ bớt việc đã lấy.", 409);
        }
        // Lô theo dõi: chia vào dòng nhập của lô (hạn dùng sớm trước).
        var date = WmsStore.Today();
        var items = await SubcontractEndpoints.ItemsAsync(conn, tx, companyId, done.Select(d => d.ItemId));
        var stock = new List<(DoneTask Task, SubcontractEndpoints.StockLine Line)>();
        var used = new Dictionary<(long?, int?), decimal>();
        var lotRows = new Dictionary<int, List<(TradeEndpoints.LotRow Lot, decimal Available)>>();
        var groups = done.GroupBy(d => (d.LineId, Lot: d.LotNo is null ? null : LotKey(d.LotNo))).ToList();
        for (var n = 0; n < groups.Count; n++)
        {
            var g = groups[n];
            var first = g.First();
            var qty = g.Sum(d => d.Quantity);
            var serials = g.SelectMany(d => d.Serials ?? []).ToList();
            var trackLot = await conn.ExecuteScalarAsync<bool>("select track_lot from items where id = @ItemId", new { first.ItemId }, tx);
            if (!trackLot)
            {
                stock.Add((first, new(first.ItemId, qty, p.WarehouseId, null, null, serials.Count > 0 ? serials : null, p.StagingBinId, n)));
                continue;
            }
            if (!lotRows.TryGetValue(first.ItemId, out var rows))
                lotRows[first.ItemId] = rows = await LotStore.UsableAsync(conn, tx, companyId, first.ItemId, date, p.WarehouseId, skipExpired: p.Kind == "sale", skipRecalled: p.Kind != "transfer");
            var left = qty;
            foreach (var (r, avail) in rows.Where(r => LotKey(r.Lot.LotNo) == (g.Key.Lot ?? "")))
            {
                if (left <= 0) break;
                var key = (r.SourceLineId, r.SourceOpeningId);
                var take = Math.Min(left, avail - used.GetValueOrDefault(key));
                if (take <= 0) continue;
                used[key] = used.GetValueOrDefault(key) + take;
                var part = serials.Count > 0 ? serials.Take((int)take).ToList() : null;
                if (part is not null) serials = serials.Skip(part.Count).ToList();
                stock.Add((first, new(first.ItemId, take, p.WarehouseId, r.SourceLineId, r.SourceOpeningId, part, p.StagingBinId, n)));
                left -= take;
            }
            if (left > 0) throw new ErpException($"{items[first.ItemId].Code}: lô {first.LotNo ?? "(không số lô)"} không còn đủ {qty:#,0.###} ở kho để giao.", 409);
        }
        var auto = await SubcontractEndpoints.AutoLotsAsync(conn, tx, companyId, stock.Select(s => s.Line).ToList(), date, items);
        var byTag = groups.Select((g, n) => (n, g.First())).ToDictionary(x => x.n, x => x.Item2);
        var wh = await WarehouseAsync(conn, tx, companyId, p.WarehouseId);
        TradeInput input;
        string? error = null;
        var post = canPost;
        switch (p.Kind)
        {
            case "sale":
            {
                var o = await conn.QuerySingleAsync<(string No, int Partner, string Currency, decimal Rate, int? Contract, int? Salesperson)>(
                    "select order_no, partner_id, currency, exchange_rate, contract_id, salesperson_id from orders where id = @OrderId", new { p.OrderId }, tx);
                var ol = (await conn.QueryAsync<(long Id, string? Desc, decimal Qty, decimal Price, decimal DiscRate, decimal DiscAmount, decimal? Vat, int? Job)>("""
                    select id, description, quantity, unit_price, discount_rate, discount_amount, vat_rate, job_id from order_lines where order_id = @OrderId
                    """, new { p.OrderId }, tx)).ToDictionary(x => x.Id);
                var invoice = wh.ShipDoc == "invoice";
                var lines = auto.Select(l =>
                {
                    var d = byTag[l.Tag];
                    var x = ol[d.OrderLineId!.Value];
                    var disc = x.DiscRate == 0 && x.DiscAmount != 0 && x.Qty != 0 ? decimal.Round(x.DiscAmount * l.Quantity / x.Qty, 2) : (decimal?)null;
                    return invoice
                        ? new TradeLineInput(l.ItemId, l.WarehouseId, null, x.Desc, l.Quantity, x.Price, x.DiscRate == 0 ? null : x.DiscRate, disc, x.Vat, null, x.Job, x.Id,
                            l.SourceLineId, l.SourceOpeningId, Serials: l.Serials, BinId: l.BinId)
                        : new TradeLineInput(l.ItemId, l.WarehouseId, null, x.Desc, l.Quantity, null, null, null, null, null, x.Job, x.Id,
                            l.SourceLineId, l.SourceOpeningId, Serials: l.Serials, BinId: l.BinId);
                }).ToList();
                var desc = $"Giao hàng theo đơn {o.No} — phiếu soạn {p.No}";
                input = invoice
                    ? new TradeInput("HD", null, date, date, o.Partner, null, null, null, desc, null, null, null, null, null, p.OrderId, 0, false, lines,
                        Currency: o.Currency, ExchangeRate: o.Currency == "VND" ? null : o.Rate, ContractId: o.Contract, SalespersonId: o.Salesperson)
                    : new TradeInput("XK", null, date, date, o.Partner, null, null, null, desc, null, null, null, null, null, p.OrderId, 0, false, lines,
                        Currency: "VND", ContractId: o.Contract, SalespersonId: o.Salesperson, Delivery: true);
                if (invoice) { post = false; error = "Hoá đơn bán để nháp — văn phòng kiểm tra, ghi sổ và phát hành hoá đơn điện tử."; }
                break;
            }
            case "production":
            {
                var po = await conn.QuerySingleAsync<(string Code, int? Job)>("select code, job_id from production_orders where id = @ProductionId", new { p.ProductionId }, tx);
                input = new TradeInput("XK", null, date, date, null, null, null, null, $"Cấp vật tư lệnh {po.Code} — phiếu soạn {p.No}", "621", null, null, null, null, null, 0, false,
                    auto.Select(l => new TradeLineInput(l.ItemId, l.WarehouseId, null, null, l.Quantity, null, null, null, null, null, po.Job, null, l.SourceLineId, l.SourceOpeningId,
                        Serials: l.Serials, BinId: l.BinId)).ToList(), Currency: "VND", ProductionOrderId: p.ProductionId);
                break;
            }
            default:
            {
                var pt = await conn.QuerySingleAsync<(string No, int Transit)>("select transfer_no, transit_warehouse_id from plant_transfers where id = @TransferId", new { p.TransferId }, tx);
                input = new TradeInput("CK", null, date, date, null, null, null, null, $"Xuất điều chuyển {pt.No} — phiếu soạn {p.No}", null, null, null, null, null, null, 0, false,
                    auto.Select(l => new TradeLineInput(l.ItemId, l.WarehouseId, pt.Transit, null, l.Quantity, null, null, null, null, null, null, null, l.SourceLineId, l.SourceOpeningId,
                        Serials: l.Serials, BinId: l.BinId)).ToList(), Currency: "VND", ExchangeRate: 1) { PlantTransferId = p.TransferId };
                break;
            }
        }
        var voucherId = await trades.SaveCheckedInTxAsync(conn, tx, companyId, userId, null, input);
        if (post && error is null)
        {
            if (await ApprovalEndpoints.BlockingRuleAsync(conn, tx, companyId, voucherId) is { } rule)
                error = $"Chứng từ cần duyệt theo quy trình \"{rule}\" — văn phòng gửi duyệt rồi ghi sổ.";
            else
            {
                await tx.SaveAsync("wms_ship");
                try
                {
                    await trades.SaveCheckedInTxAsync(conn, tx, companyId, userId, voucherId, input with { Post = true });
                    await tx.ReleaseAsync("wms_ship");
                }
                catch (Exception e) when (e is ErpException or PostgresException)
                {
                    await tx.RollbackAsync("wms_ship");
                    error = $"Chưa ghi sổ được: {(e is ErpException ee ? ee.Message : "lỗi dữ liệu")} — văn phòng mở chứng từ để xử lý.";
                }
            }
        }
        else if (!post && error is null) error = "Người xác nhận không có quyền ghi sổ — chứng từ để nháp.";
        // Lần xuất của lệnh điều chuyển gắn sau khi ghi sổ (phiếu đã gắn lệnh thì chỉ sửa qua màn Điều chuyển).
        if (p.Kind == "transfer")
            await conn.ExecuteAsync("insert into plant_transfer_moves(transfer_id, kind, move_date, voucher_id, reason, created_by) values (@TransferId, 'ship', @date::date, @voucherId, null, @userId)",
                new { p.TransferId, date, voucherId, userId }, tx);
        await conn.ExecuteAsync("""
            update wms_picks set status = 'shipped', shipped_at = now(), voucher_id = @voucherId, post_error = @error, ship_client_id = @clientId where id = @pickId
            """, new { voucherId, error, clientId, pickId }, tx);
        if (p.AndonId is int aid)
            await conn.ExecuteAsync("""
                update shopfloor_andon set accepted_at = coalesce(accepted_at, now()), accepted_by = coalesce(accepted_by, @userId), done_at = now(), done_by = @userId
                where id = @aid and done_at is null
                """, new { aid, userId }, tx);
        if (p.WaveId is int w) await RefreshWaveAsync(conn, tx, w);
        var v = await conn.QuerySingleAsync<(string No, string Status)>("select voucher_no, status from vouchers where id = @voucherId", new { voucherId }, tx);
        await Audit.WriteAsync(conn, tx, companyId, userId, "ship", "wms_picks", pickId, $"{p.No}: {v.No}{(v.Status == "posted" ? " đã ghi sổ" : $" nháp — {error}")}");
        return await ShipResultAsync(conn, tx, pickId, false);
    }

    private static async Task<object> ShipResultAsync(IDbConnection conn, IDbTransaction tx, int pickId, bool repeated)
    {
        var r = await conn.QuerySingleAsync<(string No, long? Voucher, string? VoucherNo, string? VoucherType, string? Status, string? Error)>("""
            select p.pick_no, p.voucher_id, v.voucher_no, v.voucher_type, v.status, p.post_error from wms_picks p left join vouchers v on v.id = p.voucher_id where p.id = @pickId
            """, new { pickId }, tx);
        return new { id = pickId, pick_no = r.No, voucher_id = r.Voucher, voucher_no = r.VoucherNo, voucher_type = r.VoucherType, posted = r.Status == "posted", post_error = r.Error, repeated };
    }

    // ------------------------------------------------------------------ đọc

    public const string PickListSql = """
        select p.id, p.pick_no, p.kind, p.status, p.due_date, p.created_at, p.shipped_at, p.note, p.wave_id, wv.wave_no, p.warehouse_id, w.code as warehouse_code,
               p.order_id, o.order_no, pa.name as partner_name, p.plant_transfer_id, pt.transfer_no, tw.code as to_warehouse_code,
               p.production_order_id, po.code as production_order_code, p.andon_id, st.code as station_code,
               p.assigned_worker_id, aw.name as assigned_worker_name, sb.code as staging_bin_code,
               p.voucher_id, v.voucher_no, v.voucher_type, v.status as voucher_status, p.post_error,
               (select count(*) from wms_pick_lines l where l.pick_id = p.id)::int as lines,
               (select coalesce(sum(l.quantity), 0) from wms_pick_lines l where l.pick_id = p.id) as planned,
               (select coalesce(sum(t.quantity), 0) from wms_pick_tasks t where t.pick_id = p.id and t.status = 'done') as picked,
               (select coalesce(sum(l.short_qty), 0) from wms_pick_lines l where l.pick_id = p.id) as short_qty,
               (select count(*) from wms_pick_tasks t where t.pick_id = p.id and t.status = 'open')::int as open_tasks,
               (select count(*) from wms_packages k where k.pick_id = p.id)::int as packages
        from wms_picks p join warehouses w on w.id = p.warehouse_id
        left join wms_waves wv on wv.id = p.wave_id
        left join orders o on o.id = p.order_id left join partners pa on pa.id = o.partner_id
        left join plant_transfers pt on pt.id = p.plant_transfer_id left join warehouses tw on tw.id = pt.to_warehouse_id
        left join production_orders po on po.id = p.production_order_id
        left join shopfloor_andon an on an.id = p.andon_id left join shopfloor_stations st on st.id = an.station_id
        left join shopfloor_workers aw on aw.id = p.assigned_worker_id
        left join warehouse_bins sb on sb.id = p.staging_bin_id
        left join vouchers v on v.id = p.voucher_id
        """;

    /// <summary>Phiếu soạn: dòng (cần soạn, đã lấy, giao thiếu), việc soạn, thùng.</summary>
    public static async Task<object> DetailAsync(IDbConnection conn, IDbTransaction? tx, int companyId, int pickId, int? warehouseId = null)
    {
        var head = (await conn.QueryAsync(PickListSql + " where p.id = @pickId and p.company_id = @companyId and (@warehouseId::int is null or p.warehouse_id = @warehouseId)",
            new { pickId, companyId, warehouseId }, tx)).FirstOrDefault() ?? throw new ErpException("Không tìm thấy phiếu soạn.", 404);
        var lines = await conn.QueryAsync("""
            select l.id, l.line_no, l.item_id, i.code as item_code, i.name as item_name, i.unit, i.track_lot, i.track_serial, l.quantity, l.lot_no, l.short_qty,
                   (select coalesce(sum(t.quantity), 0) from wms_pick_tasks t where t.pick_line_id = l.id and t.status = 'done') as picked,
                   (select coalesce(sum(t.quantity), 0) from wms_pick_tasks t where t.pick_line_id = l.id and t.status = 'open') as open_qty
            from wms_pick_lines l join items i on i.id = l.item_id where l.pick_id = @pickId order by l.line_no
            """, new { pickId }, tx);
        var tasks = await conn.QueryAsync("""
            select t.id, t.pick_line_id, t.status, t.item_id, i.code as item_code, i.name as item_name, i.unit, t.quantity, t.from_bin_id, fb.code as from_bin_code, fb.walk_seq,
                   t.suggested_lot, t.suggested_expiry, b.code as bin_code, t.lot_no, t.expiry_date, t.serials, k.name as worker_name, t.done_at, m.move_no, t.note
            from wms_pick_tasks t join items i on i.id = t.item_id left join warehouse_bins fb on fb.id = t.from_bin_id left join warehouse_bins b on b.id = t.bin_id
            left join shopfloor_workers k on k.id = t.worker_id left join bin_moves m on m.id = t.bin_move_id
            where t.pick_id = @pickId and t.status <> 'cancelled' order by fb.walk_seq nulls last, fb.code, t.id
            """, new { pickId }, tx);
        var packages = (await conn.QueryAsync<(int Id, int No)>("select id, package_no from wms_packages where pick_id = @pickId order by package_no", new { pickId }, tx)).ToList();
        var plines = (await conn.QueryAsync("""
            select l.id, l.package_id, i.code as item_code, i.name as item_name, i.unit, l.lot_no, l.quantity from wms_package_lines l join items i on i.id = l.item_id
            join wms_packages k on k.id = l.package_id where k.pick_id = @pickId order by l.id
            """, new { pickId }, tx)).ToLookup(l => (int)l.package_id);
        return new { pick = head, lines, tasks, packages = packages.Select(k => new { id = k.Id, package_no = k.No, lines = plines[k.Id].ToList() }) };
    }

    /// <summary>Việc soạn đang mở của một đợt / một phiếu theo thứ tự đi (máy cầm tay).</summary>
    public static async Task<List<dynamic>> RouteAsync(IDbConnection conn, IDbTransaction? tx, int companyId, int warehouseId, int? waveId, int? pickId)
    {
        var rows = (await conn.QueryAsync("""
            select t.id, t.pick_id, p.pick_no, p.kind, coalesce(pa.name, 'Điều chuyển ' || pt.transfer_no, 'Lệnh ' || po.code) as destination, t.item_id, i.code as item_code,
                   i.name as item_name, i.unit, i.track_lot, i.track_serial, t.quantity, t.from_bin_id, fb.code as from_bin_code, fb.walk_seq, t.suggested_lot, t.suggested_expiry,
                   l.lot_no as required_lot, sb.code as staging_bin_code
            from wms_pick_tasks t join wms_picks p on p.id = t.pick_id join wms_pick_lines l on l.id = t.pick_line_id join items i on i.id = t.item_id
            left join warehouse_bins fb on fb.id = t.from_bin_id join warehouse_bins sb on sb.id = p.staging_bin_id
            left join orders o on o.id = p.order_id left join partners pa on pa.id = o.partner_id
            left join plant_transfers pt on pt.id = p.plant_transfer_id left join production_orders po on po.id = p.production_order_id
            where t.company_id = @companyId and t.warehouse_id = @warehouseId and t.status = 'open' and p.status = 'open'
              and (@waveId::int is null or p.wave_id = @waveId) and (@pickId::int is null or p.id = @pickId)
            """, new { companyId, warehouseId, waveId, pickId }, tx)).ToList();
        return [.. WmsPicking.Route(rows, r => (int?)r.walk_seq, r => (string?)r.from_bin_code, r => (int)r.pick_id)];
    }

    // ------------------------------------------------------------------ đợt soạn

    public static async Task<(int Id, string No)> CreateWaveAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, int warehouseId, int[] pickIds, string? note, int? workerId)
    {
        if (pickIds.Length < 1) throw new ErpException("Chọn phiếu soạn để gom đợt.");
        var picks = (await conn.QueryAsync<(int Id, string No, int Wh, string Status, int? Wave)>(
            "select id, pick_no, warehouse_id, status, wave_id from wms_picks where id = any(@pickIds) and company_id = @companyId for update", new { pickIds, companyId }, tx)).ToList();
        if (picks.Count != pickIds.Distinct().Count()) throw new ErpException("Có phiếu soạn không tìm thấy.", 404);
        if (picks.FirstOrDefault(x => x.Wh != warehouseId) is { No: not null } other) throw new ErpException($"Phiếu {other.No} không thuộc kho đang chọn.");
        if (picks.FirstOrDefault(x => x.Status != "open") is { No: not null } closed) throw new ErpException($"Phiếu {closed.No} không còn đang soạn.");
        if (await conn.ExecuteScalarAsync<string?>("""
                select p.pick_no from wms_picks p join wms_waves w on w.id = p.wave_id where p.id = any(@pickIds) and w.status = 'open' limit 1
                """, new { pickIds }, tx) is { } inWave)
            throw new ErpException($"Phiếu {inWave} đã thuộc đợt soạn khác đang mở.");
        if (workerId is int wk && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from shopfloor_workers where id = @wk and company_id = @companyId and is_active)", new { wk, companyId }, tx))
            throw new ErpException("Nhân viên không có hoặc đã nghỉ.");
        var no = await NextNoAsync(conn, tx, companyId, "DS", "wms_waves", "wave_no");
        var id = await conn.ExecuteScalarAsync<int>("""
            insert into wms_waves(company_id, warehouse_id, wave_no, note, assigned_worker_id, created_by) values (@companyId, @warehouseId, @no, @note, @workerId, @userId) returning id
            """, new { companyId, warehouseId, no, note = Clean(note, 300, "Ghi chú"), workerId, userId }, tx);
        await conn.ExecuteAsync("update wms_picks set wave_id = @id, assigned_worker_id = coalesce(@workerId, assigned_worker_id) where id = any(@pickIds)", new { id, workerId, pickIds }, tx);
        await Audit.WriteAsync(conn, tx, companyId, userId, "create", "wms_waves", id, $"{no}: {string.Join(", ", picks.Select(x => x.No))}");
        return (id, no);
    }

    /// <summary>Số phiếu: tiền tố + yyMM + số tự tăng (PS phiếu soạn, DS đợt soạn).</summary>
    private static async Task<string> NextNoAsync(IDbConnection conn, IDbTransaction tx, int companyId, string prefix, string table, string column)
    {
        var date = WmsStore.Today();
        for (var attempt = 0; attempt < 100; attempt++)
        {
            var seq = await conn.ExecuteScalarAsync<int>("""
                insert into voucher_sequences(company_id, voucher_type, period, last_no) values (@companyId, @prefix, @p, 1)
                on conflict (company_id, voucher_type, period) do update set last_no = voucher_sequences.last_no + 1 returning last_no
                """, new { companyId, prefix, p = date.ToString("yyMM") }, tx);
            var no = VoucherRules.FormatNumber(prefix, date, seq);
            if (!await conn.ExecuteScalarAsync<bool>($"select exists(select 1 from {table} where company_id = @companyId and {column} = @no)", new { companyId, no }, tx))
                return no;
        }
        throw new ErpException("Không cấp được số phiếu.");
    }
}
