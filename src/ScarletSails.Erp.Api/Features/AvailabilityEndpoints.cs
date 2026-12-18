using System.Data;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <param name="Quantity">Số lượng theo Uom (đơn vị quy đổi của dòng; trống / đơn vị cơ bản = theo đơn vị cơ bản).</param>
/// <param name="WarehouseId">Kho xuất của dòng (258): kiểm thêm riêng kho đó. <paramref name="LineId"/>: dòng đơn đang sửa, để trừ phần đã giao.</param>
public sealed record AtpCheckLine(int ItemId, decimal Quantity, string? Uom = null, int? WarehouseId = null, long? LineId = null);
/// <param name="Date">Ngày cần giao (ngày giao của đơn; trống = hôm nay).</param>
/// <param name="OrderId">Đơn bán đang sửa: xét ở chỗ của chính đơn (thay nhu cầu đã lưu của đơn bằng số đang sửa), chỉ phần còn phải giao.</param>
public sealed record AtpCheckInput(DateTime? Date, int? OrderId, List<AtpCheckLine>? Lines);

/// <summary>
/// Khả năng đáp ứng đơn bán (156): kiểm số lượng cần giao vào ngày (dải trên đơn bán hàng), diễn biến tồn / số hứa giao được của mặt hàng, phân bổ hàng cho các
/// dòng đơn bán đang mở (đến hạn trước giao trước) — dòng không đủ hàng giao đúng hạn, ngày đủ hàng. Nguồn / nhu cầu như MRP (không gồm dự báo, đề nghị mua):
/// tồn đến hết hôm nay, đơn bán / đơn mua đang mở phần còn lại (theo ngày giao của đơn), lệnh sản xuất đang thực hiện, chứng từ kho ghi sổ ngày sau.
/// Hai mức: cả đơn vị, và riêng kho xuất ghi trên dòng đơn (tồn của kho, đơn mua nhận về kho, đơn bán xuất ở kho, lệnh sản xuất / gia công theo kho thành phẩm và kho NVL, chứng từ kho của kho). Luồng hàng chưa ghi kho chỉ tính ở mức cả đơn vị.
/// </summary>
/// <param name="ShipDate">Trống = ngày phải gửi để kịp ngày giao (gợi ý).</param>
public sealed record AtpTransferInput(int FromWarehouseId, decimal Quantity, DateTime? ShipDate = null);

/// <summary>Một phần của dòng đơn bán chuyển sang xuất ở kho khác (số lượng theo đơn vị cơ bản).</summary>
public sealed record AtpSplitPart(int WarehouseId, decimal Quantity);
/// <summary>Đổi kho xuất / chia dòng đơn bán theo kho: các phần chuyển sang kho khác; phần còn lại giữ kho cũ.</summary>
public sealed record AtpSplitInput(List<AtpSplitPart>? Parts);

public static class AvailabilityEndpoints
{
    internal sealed record SoLine(long Id, int OrderId, string OrderNo, DateTime OrderDate, DateTime? DeliveryDate, DateTime DueDate, int PartnerId,
        string PartnerCode, string PartnerName, int ItemId, string ItemCode, string ItemName, string Unit, decimal Quantity, decimal Remaining, int? WarehouseId, string? WarehouseCode);
    internal sealed record Data(DateTime Start, Dictionary<int, decimal> OnHand, Dictionary<(int Item, int Wh), decimal> OnHandAt, ILookup<int, AtpFlow> Flows, Dictionary<long, SoLine> SoLines)
    {
        /// <summary>Tồn và luồng hàng của một mặt hàng: cả đơn vị (wh null) hoặc riêng một kho.</summary>
        public (decimal OnHand, List<AtpFlow> Flows) Of(int item, int? wh)
            => wh is int w ? (OnHandAt.GetValueOrDefault((item, w)), Flows[item].Where(f => f.Warehouse == w).ToList()) : (OnHand.GetValueOrDefault(item), Flows[item].ToList());
    }
    /// <param name="AtWarehouse">Phân bổ riêng ở kho xuất của dòng; null khi dòng chưa ghi kho.</param>
    internal sealed record SoRow(SoLine Line, AtpAllocation Alloc, AtpAllocation? AtWarehouse = null)
    {
        /// <summary>ok = đủ đúng hạn; late = đủ nhưng sau ngày giao; none = các nguồn đã có không đủ; transfer = cả đơn vị đủ nhưng kho xuất không đủ đúng hạn, cần đưa hàng về kho đó.</summary>
        public string State => Alloc.Short > 0 ? Alloc.FullDate is null ? "none" : "late" : AtWarehouse is { Short: > 0 } ? "transfer" : "ok";
    }

    private static readonly DateTime Epoch = new(2000, 1, 1);

    /// <summary>Tuỳ chọn đơn vị (158): hàng chờ kiểm tra chất lượng tính vào tồn dùng được khi kiểm đáp ứng đơn bán / hoạch định vật tư.</summary>
    internal static async Task<bool> QcPendingAvailableAsync(IDbConnection conn, IDbTransaction? tx, int companyId)
        => await conn.ExecuteScalarAsync<bool?>("select qc_pending_available from company_settings where company_id = @companyId", new { companyId }, tx) ?? false;

    /// <summary>Tồn và luồng hàng của các mặt hàng (null = mọi mặt hàng có luồng hàng).</summary>
    internal static async Task<Data> LoadAsync(NpgsqlConnection conn, int companyId, DateTime start, int[]? itemIds)
    {
        start = start.Date;
        var p = new { companyId, start, items = itemIds };
        var so = (await conn.QueryAsync<SoLine>("""
            select x."Id", x."OrderId", x."OrderNo", x."OrderDate", x."DeliveryDate", x."DueDate", x."PartnerId", x."PartnerCode", x."PartnerName", x."ItemId", x."ItemCode", x."ItemName", x."Unit", x."Quantity", x."Remaining",
                   x."WarehouseId", x."WarehouseCode" from (
                select ol.id as "Id", o.id as "OrderId", o.order_no as "OrderNo", o.order_date::timestamp as "OrderDate", o.delivery_date::timestamp as "DeliveryDate",
                       coalesce(o.delivery_date, o.order_date)::timestamp as "DueDate", p.id as "PartnerId", p.code as "PartnerCode", p.name as "PartnerName",
                       ol.item_id as "ItemId", i.code as "ItemCode", i.name as "ItemName", i.unit as "Unit", ol.quantity as "Quantity",
                       ol.warehouse_id as "WarehouseId", (select w.code from warehouses w where w.id = ol.warehouse_id) as "WarehouseCode",
                       ol.quantity - coalesce((select sum(trade_order_qty(v.voucher_type, t.quantity)) from trade_lines t join vouchers v on v.id = t.voucher_id
                                               where t.order_line_id = ol.id and t.delivery_line_id is null and v.status = 'posted'), 0) as "Remaining"
                from orders o join order_lines ol on ol.order_id = o.id join items i on i.id = ol.item_id join partners p on p.id = o.partner_id
                where o.company_id = @companyId and o.kind = 'SO' and o.status = 'open' and i.item_type <> 'service'
                  and (@items::int[] is null or ol.item_id = any(@items))
            ) x where x."Remaining" > 0
            """, p)).ToList();
        // Cùng ngày giao: đơn đặt trước được giao trước (rồi theo thứ tự nhập dòng).
        var flows = so.Select(l => (l.ItemId, Flow: new AtpFlow(l.DueDate, l.Remaining, false, "SO", $"Đơn bán {l.OrderNo} · {l.PartnerCode}", l.Id,
            (l.OrderDate - Epoch).Days * 10_000_000_000L + l.Id, l.WarehouseId))).ToList();

        flows.AddRange((await conn.QueryAsync<(int ItemId, DateTime Date, decimal Qty, string Source, int? Wh)>("""
            select x.item_id, x.d, x.q, x.src, x.warehouse_id from (
                select ol.item_id, ol.warehouse_id, coalesce(o.delivery_date, o.order_date)::timestamp as d, 'Đơn mua ' || o.order_no || ' · ' || p.code as src,
                       ol.quantity - coalesce((select sum(trade_order_qty(v.voucher_type, t.quantity)) from trade_lines t join vouchers v on v.id = t.voucher_id
                                               where t.order_line_id = ol.id and t.delivery_line_id is null and v.status = 'posted'), 0) as q
                from orders o join order_lines ol on ol.order_id = o.id join items i on i.id = ol.item_id join partners p on p.id = o.partner_id
                where o.company_id = @companyId and o.kind = 'PO' and o.status = 'open' and i.item_type <> 'service'
                  and (@items::int[] is null or ol.item_id = any(@items))
            ) x where x.q > 0
            """, p)).Select(r => (r.ItemId, new AtpFlow(r.Date, r.Qty, true, "PO", r.Source, Warehouse: r.Wh))));

        var (ps, pd) = await MrpEndpoints.ProductionFlowsAsync(conn, null, companyId, start);
        var want = itemIds?.ToHashSet();
        flows.AddRange(ps.Where(f => want is null || want.Contains(f.ItemId)).Select(f => (f.ItemId, new AtpFlow(f.Date, f.Quantity, true, f.Kind, f.Source, Warehouse: f.Warehouse))));
        // Lệnh điều chuyển giữa nhà máy (270) nằm trong luồng của sản xuất: phần chưa xuất là nhu cầu ở kho xuất — giữ nhãn điều chuyển (288).
        flows.AddRange(pd.Where(f => want is null || want.Contains(f.ItemId)).Select(f => (f.ItemId, new AtpFlow(f.Date, f.Quantity, false, f.Kind == "TR" ? "TR" : "MAT", f.Source, Warehouse: f.Warehouse))));

        foreach (var s in await conn.QueryAsync<(int ItemId, DateTime Date, decimal In, decimal Out, string No, int Wh)>("""
                select item_id, posting_date::timestamp, qty_in, qty_out, voucher_type || ' ' || voucher_no, warehouse_id from stock_entries
                where company_id = @companyId and posting_date > @start::date and (@items::int[] is null or item_id = any(@items)) and not exists(select 1 from warehouses tw where tw.id = warehouse_id and tw.is_transit)
                """, p))
        {
            if (s.In > 0) flows.Add((s.ItemId, new AtpFlow(s.Date, s.In, true, "IN", $"Nhập kho {s.No}", Warehouse: s.Wh)));
            if (s.Out > 0) flows.Add((s.ItemId, new AtpFlow(s.Date, s.Out, false, "OUT", $"Xuất kho {s.No}", Warehouse: s.Wh)));
        }

        // Hàng khoá kiểm tra chất lượng (158): không đạt chưa xử lý luôn trừ; chờ kiểm trừ trừ khi đơn vị chọn tính vào tồn dùng được.
        var pendingOk = await QcPendingAvailableAsync(conn, null, companyId);
        var hp = new { companyId, start, items = itemIds, pendingOk };
        foreach (var h in await conn.QueryAsync<(int ItemId, DateTime Date, decimal Qty, string No, int Wh)>("""
                select m.item_id, m.d::timestamp, sum(m.qty), q.insp_no, m.warehouse_id from qc_hold_moves m join qc_inspections q on q.id = m.inspection_id
                where m.company_id = @companyId and m.d > @start::date and (@items::int[] is null or m.item_id = any(@items))
                  and (not @pendingOk or m.stage = 'rejected')
                group by m.item_id, m.d, q.insp_no, m.warehouse_id having sum(m.qty) <> 0
                """, hp))
            flows.Add((h.ItemId, h.Qty > 0
                ? new AtpFlow(h.Date, h.Qty, false, "QC", $"Khoá kiểm tra chất lượng {h.No}", Warehouse: h.Wh)
                : new AtpFlow(h.Date, -h.Qty, true, "QC", $"Giải phóng / xử lý hàng kiểm {h.No}", Warehouse: h.Wh)));

        var onHand = (await conn.QueryAsync<(int ItemId, int Wh, decimal Qty)>("""
            select item_id, coalesce(warehouse_id, 0), sum(q) from (
                select item_id, warehouse_id, quantity as q from item_openings where company_id = @companyId and (@items::int[] is null or item_id = any(@items))
                union all
                select item_id, warehouse_id, qty_in - qty_out from stock_entries where company_id = @companyId and posting_date <= @start::date
                  and (@items::int[] is null or item_id = any(@items)) and not exists(select 1 from warehouses tw where tw.id = warehouse_id and tw.is_transit)
                union all
                select item_id, warehouse_id, -qty from qc_hold_moves where company_id = @companyId and d <= @start::date
                  and (@items::int[] is null or item_id = any(@items)) and (not @pendingOk or stage = 'rejected')
                union all
                -- Lô đang thu hồi có chặn (159): không bán / đưa vào sản xuất được — trừ tồn của lô đến ngày tính.
                select m.item_id, m.warehouse_id, -m.quantity from lot_moves m left join vouchers v on v.id = m.move_voucher_id
                where m.company_id = @companyId and (@items::int[] is null or m.item_id = any(@items)) and (v.id is null or v.posting_date <= @start::date)
                  and exists(select 1 from lot_recall_blocked b where b.company_id = m.company_id and (b.lot_line_id = m.lot_line_id or b.lot_opening_id = m.lot_opening_id))
            ) x group by item_id, coalesce(warehouse_id, 0)
            """, hp)).ToList();
        return new Data(start, onHand.GroupBy(x => x.ItemId).ToDictionary(g => g.Key, g => g.Sum(x => x.Qty)), onHand.ToDictionary(x => (x.ItemId, x.Wh), x => x.Qty), flows.ToLookup(x => x.ItemId, x => x.Flow), so.ToDictionary(l => l.Id));
    }

    /// <summary>Phân bổ hàng cho mọi dòng đơn bán đang mở (của mặt hàng itemId nếu có).</summary>
    internal static async Task<List<SoRow>> SalesOrderRowsAsync(NpgsqlConnection conn, int companyId, DateTime start, int? itemId = null)
    {
        var d = await LoadAsync(conn, companyId, start, itemId is int x ? [x] : null);
        var rows = new List<SoRow>();
        foreach (var item in d.SoLines.Values.Select(l => l.ItemId).Distinct())
        {
            var at = d.SoLines.Values.Where(l => l.ItemId == item).Select(l => l.WarehouseId).OfType<int>().Distinct()
                .SelectMany(w => Atp.Allocate(d.Of(item, w).OnHand, d.Start, d.Of(item, w).Flows)).ToDictionary(a => a.Ref);
            foreach (var a in Atp.Allocate(d.OnHand.GetValueOrDefault(item), d.Start, d.Flows[item]))
                rows.Add(new SoRow(d.SoLines[a.Ref], a, at.GetValueOrDefault(a.Ref)));
        }
        return rows.OrderBy(r => r.Line.DueDate).ThenBy(r => r.Line.OrderDate).ThenBy(r => r.Line.Id).ToList();
    }

    private static async Task<(SoLine Line, decimal Short, List<AtpSource> Sources)> SourcesAsync(NpgsqlConnection conn, HttpContext ctx, int companyId, long lineId)
    {
        var itemId = await conn.ExecuteScalarAsync<int?>("""
            select ol.item_id from order_lines ol join orders o on o.id = ol.order_id where ol.id = @lineId and o.company_id = @companyId and o.kind = 'SO'
            """, new { lineId, companyId }) ?? throw new ErpException("Không tìm thấy dòng đơn bán.", 404);
        var today = DateTime.Today;
        var d = await LoadAsync(conn, companyId, today, [itemId]);
        var line = d.SoLines.GetValueOrDefault(lineId) ?? throw new ErpException("Dòng đơn bán đã giao đủ hoặc đơn không còn mở.");
        if (line.WarehouseId is not int wh) throw new ErpException("Dòng đơn bán chưa ghi kho xuất.");
        var (oh, fl) = d.Of(itemId, wh);
        var mine = Atp.Allocate(oh, today, fl).FirstOrDefault(a => a.Ref == lineId);
        var shortAt = mine?.Short ?? line.Remaining;
        var whs = (await conn.QueryAsync<(int Id, string Code, string Name, int? PlantId, string? PlantCode)>("""
            select w.id, w.code, w.name, w.plant_id, p.code from warehouses w left join plants p on p.id = w.plant_id
            where w.company_id = @companyId and w.is_active and not w.is_transit and coalesce(w.inventory_account, '') not like '157%'
            order by w.code
            """, new { companyId })).ToList();
        var dest = whs.FirstOrDefault(w => w.Id == wh);
        var days = (await conn.QueryAsync<(int Plant, int Source, int Days)>("""
            select plant_id, source_plant_id, transfer_days from item_plants where item_id = @itemId and source_plant_id is not null
            """, new { itemId })).ToDictionary(x => (x.Plant, x.Source), x => x.Days);
        var need = shortAt > 0 ? shortAt : line.Remaining;
        var list = new List<AtpSource>();
        foreach (var w in whs.Where(w => w.Id != wh && ctx.DataScope().WarehouseOk(w.Id)))
        {
            var same = w.PlantId == dest.PlantId;
            int? td = same ? 0 : w.PlantId is int sp && dest.PlantId is int dp && days.TryGetValue((dp, sp), out var x) ? x : null;
            var ship = AtpSources.ShipDate(line.DueDate, td ?? 0, today);
            var (o2, f2) = d.Of(itemId, w.Id);
            var c = Atp.Check(o2, today, f2, ship, need);
            if (c.Available <= 0 && c.EarliestDate is null) continue;
            list.Add(new AtpSource(w.Id, w.Code, w.Name, w.PlantId, w.PlantCode, same, td, ship, ship.AddDays(td ?? 0), c.Available, c.Ok(need) ? ship : c.EarliestDate, need) { DueDate = line.DueDate });
        }
        return (line, shortAt, AtpSources.Rank(list));
    }

    internal sealed record SplitLine(long LineId, int LineNo, int? WarehouseId, string? WarehouseCode, decimal Quantity, bool Added);

    /// <summary>
    /// Đổi kho xuất / chia dòng đơn bán theo kho. Đơn đang thực hiện, mặt hàng có tồn kho. Chỉ chuyển phần chưa giao: phần đã lập phiếu giao / hoá đơn (cả chưa ghi sổ)
    /// ở lại dòng gốc để giữ liên kết. Chuyển cả dòng sang một kho (chưa giao gì) = đổi kho xuất của dòng; còn lại mỗi phần thành một dòng mới ngay sau dòng gốc
    /// (cùng đơn giá, tỷ lệ chiết khấu, thuế suất, khuyến mại, mã thống kê, đơn vị quy đổi), dòng gốc giữ phần còn lại. Tổng tiền đơn cộng lại theo các dòng.
    /// </summary>
    internal static async Task<List<SplitLine>> SplitLineInTxAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, long lineId, IReadOnlyList<AtpSplitPart> parts)
    {
        if (parts.Count == 0) throw new ErpException("Chưa nhập kho và số lượng chuyển.");
        if (parts.Count > 20) throw new ErpException("Tối đa 20 kho cho một dòng.");
        var head = await conn.QuerySingleOrDefaultAsync<(int OrderId, string OrderNo, string Status, string Currency)>("""
            select o.id, o.order_no, o.status, o.currency from order_lines ol join orders o on o.id = ol.order_id
            where ol.id = @lineId and o.company_id = @companyId and o.kind = 'SO' for update of o
            """, new { lineId, companyId }, tx);
        if (head.OrderNo is null) throw new ErpException("Không tìm thấy dòng đơn bán.", 404);
        if (head.Status != "open") throw new ErpException($"Đơn {head.OrderNo} không ở trạng thái đang thực hiện — sửa kho xuất ngay trên đơn.");
        var l = await conn.QuerySingleAsync<(int LineNo, string ItemType, int? WarehouseId, decimal Quantity, decimal UnitPrice, decimal Amount, decimal DiscountRate,
            decimal DiscountAmount, decimal? VatRate, decimal VatAmount, string? Uom, decimal? UomFactor, decimal? UomQty, decimal? UomPrice)>("""
            select ol.line_no, i.item_type, ol.warehouse_id, ol.quantity, ol.unit_price, ol.amount, ol.discount_rate, ol.discount_amount, ol.vat_rate, ol.vat_amount,
                   ol.uom, ol.uom_factor, ol.uom_qty, ol.uom_price
            from order_lines ol join items i on i.id = ol.item_id where ol.id = @lineId
            """, new { lineId }, tx);
        if (l.ItemType == "service") throw new ErpException("Dòng dịch vụ không có kho xuất.");
        if (parts.Any(p => p.Quantity <= 0)) throw new ErpException("Số lượng chuyển phải lớn hơn 0.");
        var whIds = parts.Select(p => p.WarehouseId).ToArray();
        if (whIds.Distinct().Count() != whIds.Length) throw new ErpException("Mỗi kho chỉ nhập một lần.");
        if (l.WarehouseId is int cur && whIds.Contains(cur)) throw new ErpException("Kho chuyển sang trùng kho xuất hiện tại của dòng.");
        var whs = (await conn.QueryAsync<(int Id, string Code)>("""
            select id, code from warehouses where company_id = @companyId and id = any(@whIds) and is_active and not is_subcontract and not is_transit
              and coalesce(inventory_account, '') not like '157%'
            """, new { companyId, whIds }, tx)).ToDictionary(x => x.Id, x => x.Code);
        if (whs.Count != whIds.Length)
            throw new ErpException("Kho xuất không hợp lệ: phải là kho đang dùng của đơn vị, không phải kho đi đường, kho hàng gửi bán hay kho tại bên gia công.");
        // Phần đã lập phiếu giao / hoá đơn theo dòng (cả chưa ghi sổ) — giữ ở dòng gốc.
        var linked = await conn.ExecuteScalarAsync<decimal>(
            "select coalesce(sum(quantity), 0) from trade_lines where order_line_id = @lineId and delivery_line_id is null", new { lineId }, tx);
        var free = l.Quantity - linked;
        var sum = parts.Sum(p => p.Quantity);
        if (sum > free)
            throw new ErpException(linked > 0
                ? $"Dòng còn {free:0.###} chưa lập phiếu giao / hoá đơn ({linked:0.###} đã lập), không chuyển được {sum:0.###}."
                : $"Tổng số chuyển {sum:0.###} vượt số lượng của dòng ({l.Quantity:0.###}).");
        var decimals = await conn.ExecuteScalarAsync<int?>("select decimals from currencies where code = @c", new { c = head.Currency }, tx) ?? 0;
        var money = new OrderLineMoney(l.Quantity, l.UnitPrice, l.Amount, l.DiscountRate, l.DiscountAmount, l.VatRate, l.VatAmount,
            l.Uom is null ? null : l.UomFactor, l.Uom is null ? null : l.UomQty, l.Uom is null ? null : l.UomPrice);
        var curCode = l.WarehouseId is int cw ? await conn.ExecuteScalarAsync<string?>("select code from warehouses where id = @cw", new { cw }, tx) : null;
        var whole = linked == 0 && sum == l.Quantity;
        var result = new List<SplitLine>();
        string detail;
        if (whole && parts.Count == 1)
        {
            await conn.ExecuteAsync("update order_lines set warehouse_id = @w where id = @lineId", new { w = parts[0].WarehouseId, lineId }, tx);
            await conn.ExecuteAsync("update orders set updated_by = @userId, updated_at = now() where id = @oid", new { oid = head.OrderId, userId }, tx);
            result.Add(new SplitLine(lineId, l.LineNo, parts[0].WarehouseId, whs[parts[0].WarehouseId], l.Quantity, false));
            detail = $"SO {head.OrderNo}: dòng {l.LineNo} đổi kho xuất {curCode ?? "(trống)"} → {whs[parts[0].WarehouseId]}";
        }
        else
        {
            var moved = whole ? parts.Skip(1).ToList() : parts.ToList();
            var (rest, ps) = OrderLineSplit.Split(money, moved.Select(p => p.Quantity).ToList(), decimals);
            var restWh = whole ? parts[0].WarehouseId : l.WarehouseId;
            await conn.ExecuteAsync("""
                update order_lines set quantity = @Quantity, amount = @Amount, discount_amount = @DiscountAmount, vat_amount = @VatAmount, uom_qty = @UomQuantity, warehouse_id = @restWh
                where id = @lineId
                """, new { rest.Quantity, rest.Amount, rest.DiscountAmount, rest.VatAmount, rest.UomQuantity, restWh, lineId }, tx);
            result.Add(new SplitLine(lineId, l.LineNo, restWh, whole ? whs[parts[0].WarehouseId] : curCode, rest.Quantity, false));
            await conn.ExecuteAsync("update order_lines set line_no = line_no + @n where order_id = @oid and line_no > @ln",
                new { n = moved.Count, oid = head.OrderId, ln = l.LineNo }, tx);
            for (var k = 0; k < moved.Count; k++)
            {
                var p = ps[k];
                var no = l.LineNo + k + 1;
                var id = await conn.ExecuteScalarAsync<long>("""
                    insert into order_lines(order_id, line_no, item_id, description, quantity, unit_price, amount, discount_rate, discount_amount, vat_rate, vat_amount,
                        promotion_id, stat_code_id, uom, uom_factor, uom_qty, uom_price, job_id, expense_item_id, warehouse_id)
                    select order_id, @no, item_id, description, @Quantity, unit_price, @Amount, discount_rate, @DiscountAmount, vat_rate, @VatAmount,
                        promotion_id, stat_code_id, uom, uom_factor, @UomQuantity, uom_price, job_id, expense_item_id, @w
                    from order_lines where id = @lineId
                    returning id
                    """, new { no, p.Quantity, p.Amount, p.DiscountAmount, p.VatAmount, p.UomQuantity, w = moved[k].WarehouseId, lineId }, tx);
                result.Add(new SplitLine(id, no, moved[k].WarehouseId, whs[moved[k].WarehouseId], p.Quantity, true));
            }
            await conn.ExecuteAsync("""
                update orders o set total_goods = x.g, total_discount = x.d, total_vat = x.v, total_amount = x.g - x.d + x.v, updated_by = @userId, updated_at = now()
                from (select sum(amount) g, sum(discount_amount) d, sum(vat_amount) v from order_lines where order_id = @oid) x where o.id = @oid
                """, new { oid = head.OrderId, userId }, tx);
            detail = $"SO {head.OrderNo}: dòng {l.LineNo} chia kho — " + string.Join(", ", result.Select(r => $"{r.WarehouseCode ?? "(trống)"} {r.Quantity:0.###}"));
        }
        await Audit.WriteAsync(conn, tx, companyId, userId, "update", "order", head.OrderId, detail);
        return result;
    }


    private static object RowJson(SoRow r, DateTime today) => new
    {
        line_id = r.Line.Id, order_id = r.Line.OrderId, order_no = r.Line.OrderNo, order_date = r.Line.OrderDate, delivery_date = r.Line.DeliveryDate,
        due_date = r.Line.DueDate, partner_id = r.Line.PartnerId, partner_code = r.Line.PartnerCode, partner_name = r.Line.PartnerName,
        item_id = r.Line.ItemId, item_code = r.Line.ItemCode, item_name = r.Line.ItemName, unit = r.Line.Unit, quantity = r.Line.Quantity,
        warehouse_code = r.Line.WarehouseCode, warehouse_id = r.Line.WarehouseId, warehouse_short = r.AtWarehouse?.Short ?? 0, warehouse_full_date = r.AtWarehouse is { Short: > 0 } w ? w.FullDate : null,
        remaining = r.Line.Remaining, on_time = r.Alloc.OnTime, @short = r.Alloc.Short, full_date = r.Alloc.FullDate, state = r.State,
        days_late = r.Alloc.FullDate is DateTime f && f > r.Line.DueDate ? (f - r.Line.DueDate).Days : (int?)null,
        overdue = r.Line.DueDate < today,
    };

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/atp").RequireAuthorization().CompanyScope();

        // Kiểm các dòng (đơn bán đang lập / sửa) giao vào một ngày: cộng theo mặt hàng, quy về đơn vị cơ bản.
        g.MapPost("/check", async (HttpContext ctx, Db db, AtpCheckInput i) =>
        {
            var companyId = ctx.CompanyId();
            var lines = (i.Lines ?? []).Where(l => l.ItemId > 0 && l.Quantity > 0).ToList();
            if (lines.Count > 500) throw new ErpException("Tối đa 500 dòng.");
            await using var conn = await db.OpenAsync();
            var settings = await SystemExtraEndpoints.SettingsAsync(conn, companyId);
            var ids = lines.Select(l => l.ItemId).Distinct().ToArray();
            var items = (await conn.QueryAsync<(int Id, string Code, string Name, string Unit)>(
                "select id, code, name, unit from items where company_id = @companyId and id = any(@ids) and item_type <> 'service'", new { companyId, ids }))
                .ToDictionary(x => x.Id);
            var factors = (await conn.QueryAsync<(int ItemId, string Unit, decimal Factor)>(
                "select item_id, unit, factor from item_units where company_id = @companyId and item_id = any(@ids)", new { companyId, ids }))
                .ToDictionary(x => (x.ItemId, x.Unit.ToLowerInvariant()), x => x.Factor);
            decimal Base(AtpCheckLine l) => l.Quantity * (string.IsNullOrWhiteSpace(l.Uom) ? 1 : factors.GetValueOrDefault((l.ItemId, l.Uom.Trim().ToLowerInvariant()), 1m));
            var need = lines.Where(l => items.ContainsKey(l.ItemId)).GroupBy(l => l.ItemId).ToDictionary(gr => gr.Key, gr => gr.Sum(Base));
            // Riêng kho xuất ghi trên dòng (trong phạm vi dữ liệu của người xem): trừ phần dòng đó đã giao.
            var sent = i.OrderId is int oid0 ? (await conn.QueryAsync<(long Line, decimal Done)>("""
                select ol.id, sum(trade_order_qty(v.voucher_type, t.quantity)) from orders o join order_lines ol on ol.order_id = o.id join trade_lines t on t.order_line_id = ol.id join vouchers v on v.id = t.voucher_id
                where o.id = @oid0 and o.company_id = @companyId and t.delivery_line_id is null and v.status = 'posted' group by ol.id
                """, new { oid0, companyId })).ToDictionary(x => x.Line, x => x.Done) : [];
            var needAt = lines.Where(l => items.ContainsKey(l.ItemId) && l.WarehouseId is not null && ctx.DataScope().WarehouseOk(l.WarehouseId)).GroupBy(l => (l.ItemId, Wh: l.WarehouseId!.Value))
                .Select(gr => (gr.Key.ItemId, gr.Key.Wh, Quantity: gr.Sum(l => Math.Max(0, Base(l) - (l.LineId is long k ? sent.GetValueOrDefault(k) : 0))))).Where(x => x.Quantity > 0).ToLookup(x => x.ItemId);
            var codes = (await conn.QueryAsync<(int Id, string Code)>("select id, code from warehouses where company_id = @companyId", new { companyId })).ToDictionary(x => x.Id, x => x.Code);
            // Đơn đang sửa đã giao một phần: chỉ kiểm phần còn phải giao.
            if (i.OrderId is int oid)
                foreach (var (itemId, done) in await conn.QueryAsync<(int, decimal)>("""
                        select ol.item_id, sum(trade_order_qty(v.voucher_type, t.quantity)) from orders o join order_lines ol on ol.order_id = o.id
                        join trade_lines t on t.order_line_id = ol.id join vouchers v on v.id = t.voucher_id
                        where o.id = @oid and o.company_id = @companyId and t.delivery_line_id is null and v.status = 'posted'
                        group by ol.item_id
                        """, new { oid, companyId }))
                    if (need.ContainsKey(itemId)) need[itemId] = Math.Max(0, need[itemId] - done);
            foreach (var k in need.Where(x => x.Value <= 0).Select(x => x.Key).ToList()) need.Remove(k);
            var today = DateTime.Today;
            var date = (i.Date ?? today).Date;
            var d = await LoadAsync(conn, companyId, today, need.Keys.ToArray());
            // Đơn mới: nhu cầu thêm, không lấy hàng đã hứa cho các đơn đã có. Đơn đã có (đang sửa): xét như phân bổ (đến hạn trước giao trước) ở chỗ của
            // chính đơn (thứ tự theo ngày đặt) với số lượng / ngày giao đang sửa — để mở lại một đơn đang đủ hàng không bị báo thiếu.
            var orderDate = i.OrderId is int oid2
                ? await conn.ExecuteScalarAsync<DateTime?>("select order_date::timestamp from orders where id = @oid2 and company_id = @companyId", new { oid2, companyId })
                : null;
            AtpCheck CheckOne(int item, int? wh, decimal quantity)
            {
                var (onHand, flows) = d.Of(item, wh);
                if (orderDate is not DateTime od) return Atp.Check(onHand, today, flows, date, quantity);
                var own = flows.Where(f => f.Ref is long r && d.SoLines[r].OrderId == i.OrderId).ToList();
                var prio = own.Count > 0 ? own.Min(f => f.Priority) : (od - Epoch).Days * 10_000_000_000L + 9_999_999_999L;
                var a = Atp.Allocate(onHand, today, flows.Where(f => !own.Contains(f)).Append(new AtpFlow(date, quantity, false, "SO", "Đơn đang sửa", -1, prio))).First(x => x.Ref == -1);
                return new AtpCheck(a.Date, a.OnTime, a.FullDate);
            }
            var res = need.Select(n =>
            {
                var it = items[n.Key];
                var c = CheckOne(n.Key, null, n.Value);
                // Chỉ trả các kho xuất không đủ giao vào ngày đó.
                var at = needAt[n.Key].Select(x => (x.Wh, x.Quantity, Check: CheckOne(n.Key, x.Wh, x.Quantity))).Where(x => !x.Check.Ok(x.Quantity))
                    .Select(x => new { warehouse_id = x.Wh, warehouse_code = codes.GetValueOrDefault(x.Wh), quantity = decimal.Round(x.Quantity, 3), available = x.Check.Available, earliest_date = x.Check.EarliestDate }).ToList();
                return new
                {
                    item_id = n.Key, item_code = it.Code, item_name = it.Name, unit = it.Unit, quantity = decimal.Round(n.Value, 3),
                    on_hand = d.OnHand.GetValueOrDefault(n.Key), available = c.Available, ok = c.Ok(n.Value), earliest_date = c.EarliestDate,
                    @short = Math.Max(0, decimal.Round(n.Value - c.Available, 3)), warehouses = at,
                };
            }).OrderBy(x => x.ok && x.warehouses.Count == 0).ThenBy(x => x.item_code).ToList();
            return Results.Ok(new { enabled = settings.AtpCheck, today, date = date < today ? today : date, items = res });
        }).RequirePerm(Perm.VoucherView).ScopeAware();

        // Diễn biến tồn dự kiến / số hứa giao được của một mặt hàng + phân bổ cho các dòng đơn bán của nó.
        g.MapGet("/items/{itemId:int}", async (HttpContext ctx, Db db, int itemId, int? warehouseId) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var item = await conn.QuerySingleOrDefaultAsync<(int Id, string Code, string Name, string Unit)>(
                "select id, code, name, unit from items where id = @itemId and company_id = @companyId and item_type <> 'service'", new { itemId, companyId });
            if (item.Id == 0) throw new ErpException("Không tìm thấy mặt hàng tồn kho.", 404);
            var today = DateTime.Today;
            var d = await LoadAsync(conn, companyId, today, [itemId]);
            var (onHand, flows) = d.Of(itemId, warehouseId);
            var alloc = Atp.Allocate(onHand, today, flows).ToDictionary(a => a.Ref);
            var points = Atp.Timeline(onHand, today, flows).Select(x => new
            {
                date = x.Date, kind = x.Kind, source = x.Source, @in = x.In, @out = x.Out, balance = x.Balance, available = x.Available,
                line_id = x.Ref, order_id = x.Ref is long r ? d.SoLines[r].OrderId : (int?)null,
                @short = x.Ref is long r2 && alloc.TryGetValue(r2, out var a) ? a.Short : (decimal?)null,
                full_date = x.Ref is long r3 && alloc.TryGetValue(r3, out var a3) ? a3.FullDate : null,
            }).ToList();
            var daily = Atp.Daily(onHand, today, flows);
            return Results.Ok(new
            {
                item_id = item.Id, item_code = item.Code, item_name = item.Name, unit = item.Unit, today, on_hand = onHand,
                warehouse_code = warehouseId is int wid ? await conn.ExecuteScalarAsync<string?>("select code from warehouses where id = @wid and company_id = @companyId", new { wid, companyId }) : null,
                available_now = Atp.AvailableOn(daily, today), ending = daily[^1].Balance, points,
            });
        }).RequirePerm(Perm.VoucherView);

        // Các dòng đơn bán đang mở: đáp ứng đúng hạn được bao nhiêu, ngày đủ hàng.
        // Nguồn hàng khác cho dòng đơn bán thiếu ở kho xuất (288): mỗi kho khác (trong phạm vi dữ liệu, không phải kho đi đường / gửi đại lý) dư ra được bao nhiêu
        // vào ngày phải gửi để kịp ngày giao. Khác nhà máy: số ngày vận chuyển khai ở mặt hàng theo nhà máy (nhà máy nhận, nhà máy cấp).
        g.MapGet("/lines/{lineId:long}/sources", async (HttpContext ctx, Db db, long lineId) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var (line, shortAt, sources) = await SourcesAsync(conn, ctx, companyId, lineId);
            // Gợi ý chia phần thiếu sang các kho khác xuất thẳng (theo thứ tự gợi ý, kho về kịp hạn).
            var suggest = AtpSources.Spread(sources, shortAt > 0 ? shortAt : line.Remaining);
            return Results.Ok(new
            {
                line_id = line.Id, order_no = line.OrderNo, item_id = line.ItemId, item_code = line.ItemCode, item_name = line.ItemName, unit = line.Unit, due_date = line.DueDate,
                warehouse_id = line.WarehouseId, warehouse_code = line.WarehouseCode, remaining = line.Remaining, @short = shortAt,
                plants = await PlantStore.ContextAsync(conn, null, companyId) is not null,
                sources = sources.Select(x => new
                {
                    suggest = suggest.GetValueOrDefault(x.WarehouseId),
                    warehouse_id = x.WarehouseId, warehouse_code = x.WarehouseCode, warehouse_name = x.WarehouseName, plant_id = x.PlantId, plant_code = x.PlantCode, same_plant = x.SamePlant,
                    transfer_days = x.TransferDays, ship_date = x.ShipDate, arrive_date = x.ArriveDate, available = x.Available, full_on_time = x.FullOnTime,
                    earliest_ship = x.EarliestShip, earliest_arrive = x.EarliestArrive,
                }),
            });
        }).RequirePerm(Perm.VoucherView).ScopeAware();

        // Lập lệnh điều chuyển từ kho của nhà máy khác về kho xuất của dòng đơn bán (288).
        g.MapPost("/lines/{lineId:long}/transfer", async (HttpContext ctx, Db db, long lineId, AtpTransferInput i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var (line, _, sources) = await SourcesAsync(conn, ctx, companyId, lineId);
            var src = sources.FirstOrDefault(x => x.WarehouseId == i.FromWarehouseId) ?? throw new ErpException("Kho cấp không có trong các nguồn gợi ý của dòng này.");
            if (src.SamePlant) throw new ErpException($"Kho {src.WarehouseCode} cùng nhà máy với kho xuất — lập phiếu chuyển kho, không cần lệnh điều chuyển.");
            if (i.Quantity <= 0 || decimal.Round(i.Quantity, 3) != i.Quantity) throw new ErpException("Số lượng lớn hơn 0, tối đa 3 số lẻ.");
            var ship = (i.ShipDate ?? src.ShipDate).Date;
            if (ship < DateTime.Today) throw new ErpException("Ngày xuất không được trước hôm nay.");
            await using var tx = await conn.BeginTransactionAsync();
            var (id, no) = await PlantTransferEndpoints.CreateInTxAsync(conn, tx, companyId, ctx.UserId(), new PlantTransferInput(null, DateTime.Today, ship, ship.AddDays(src.TransferDays ?? 0),
                src.WarehouseId, line.WarehouseId!.Value, $"Cho đơn bán {line.OrderNo} · {line.PartnerCode}", [new PlantTransferLineInput(line.ItemId, i.Quantity)]));
            await tx.CommitAsync();
            return Results.Ok(new { id, transfer_no = no });
        }).RequirePerm(Perm.VoucherEdit).ScopeAware();

        // Đổi kho xuất / chia dòng đơn bán theo kho: xuất thẳng phần thiếu từ kho khác (cùng hoặc khác nhà máy) thay vì chuyển hàng về kho xuất.
        g.MapPost("/lines/{lineId:long}/split", async (HttpContext ctx, Db db, long lineId, AtpSplitInput i) =>
        {
            var companyId = ctx.CompanyId();
            var parts = i.Parts ?? [];
            if (parts.Any(p => !ctx.DataScope().WarehouseOk(p.WarehouseId))) throw new ErpException("Kho ngoài phạm vi dữ liệu của bạn.", 403);
            await using var conn = await db.OpenAsync();
            var orderId = await conn.ExecuteScalarAsync<int?>("""
                select o.id from order_lines ol join orders o on o.id = ol.order_id where ol.id = @lineId and o.company_id = @companyId and o.kind = 'SO'
                """, new { lineId, companyId }) ?? throw new ErpException("Không tìm thấy dòng đơn bán.", 404);
            await DataScopeGuard.OrderAsync(ctx, conn, orderId);
            await using var tx = await conn.BeginTransactionAsync();
            var lines = await SplitLineInTxAsync(conn, tx, companyId, ctx.UserId(), lineId, parts);
            await tx.CommitAsync();
            return Results.Ok(new
            {
                order_id = orderId,
                lines = lines.Select(x => new { line_id = x.LineId, line_no = x.LineNo, warehouse_id = x.WarehouseId, warehouse_code = x.WarehouseCode, quantity = x.Quantity, added = x.Added }),
            });
        }).RequirePerm(Perm.VoucherEdit).ScopeAware();


        g.MapGet("/sales-orders", async (HttpContext ctx, Db db, DateTime? to, int? partnerId, int? itemId, bool? onlyShort) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var today = DateTime.Today;
            var rows = (await SalesOrderRowsAsync(conn, companyId, today, itemId))
                .Where(r => (to is null || r.Line.DueDate <= to.Value.Date) && (partnerId is null || r.Line.PartnerId == partnerId)
                            && (onlyShort != true || r.State != "ok"))
                .ToList();
            return Results.Ok(new { today, rows = rows.Select(r => RowJson(r, today)) });
        }).RequirePerm(Perm.VoucherView);
    }
}
