using System.Data;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Serial trên chứng từ hàng (144): lưu serial của dòng, kiểm số serial = số lượng khi ghi sổ, kiểm chuỗi nhập / xuất / chuyển của từng serial
/// (chứng từ đã ghi sổ + tồn đầu kỳ) sau mỗi lần lưu, ghi sổ, bỏ ghi sổ, xoá.
/// </summary>
public static class SerialStore
{
    private sealed record MoveRow(long SerialId, DateTime PostingDate, long VoucherId, string VoucherType, string VoucherNo, bool IsDelivery,
        int? WarehouseId, int? ToWarehouseId, int? PartnerId, int? WarrantyMonths);

    private sealed record LineRow(long Id, int LineNo, int ItemId, string ItemCode, string ItemType, bool Track, int Warranty, decimal Quantity, long? DeliveryLineId);

    /// <summary>Serial đang ghi trên các dòng của chứng từ.</summary>
    public static async Task<long[]> IdsAsync(IDbConnection conn, IDbTransaction tx, long voucherId)
        => (await conn.QueryAsync<long>("""
            select m.serial_id from trade_line_serials m join trade_lines t on t.id = m.trade_line_id where t.voucher_id = @voucherId
            """, new { voucherId }, tx)).ToArray();

    /// <summary>Dòng hàng có làm thay đổi tồn kho (serial ghi được): loại chứng từ có nhập / xuất / chuyển, không phải dịch vụ, không phải dòng hoá đơn lập từ phiếu giao.</summary>
    private static bool Moves(TradeTypeDef def, string itemType, long? deliveryLineId) => def.Move != StockMove.None && itemType != "service" && deliveryLineId is null;

    /// <summary>Ghi serial của các dòng vừa lưu (dòng cũ đã xoá cùng serial). Dòng nhập tạo serial mới; dòng xuất / chuyển / trả lại dùng serial đã có.</summary>
    internal static async Task SaveLinesAsync(IDbConnection conn, IDbTransaction tx, int companyId, long voucherId, TradeTypeDef def, bool delivery,
        IReadOnlyList<TradeLineInput> inputs)
    {
        if (inputs.All(l => l.Serials is null || l.Serials.All(string.IsNullOrWhiteSpace))) return;
        var rows = (await conn.QueryAsync<LineRow>("""
            select t.id, t.line_no, t.item_id, i.code as item_code, i.item_type, i.track_serial as track, i.warranty_months as warranty, t.quantity, t.delivery_line_id
            from trade_lines t join items i on i.id = t.item_id where t.voucher_id = @voucherId order by t.line_no
            """, new { voucherId }, tx)).ToDictionary(r => r.LineNo);
        var sale = def.Code == "HD" || (def.Code == "XK" && delivery);
        for (var i = 0; i < inputs.Count; i++)
        {
            var where = $"Dòng {i + 1}";
            var serials = SerialRules.Normalize(where, inputs[i].Serials);
            if (serials.Count == 0) continue;
            var r = rows[i + 1];
            if (!r.Track) throw new ErpException($"{where}: mặt hàng {r.ItemCode} không theo dõi serial.");
            if (!Moves(def, r.ItemType, r.DeliveryLineId))
                throw new ErpException($"{where}: dòng không nhập / xuất kho — không ghi serial (hoá đơn lập từ phiếu giao ghi serial ở phiếu giao).");
            if (serials.Count > r.Quantity) throw new ErpException($"{where}: {serials.Count} serial nhiều hơn số lượng {r.Quantity:0.###}.");
            foreach (var s in serials)
            {
                long? sid = await conn.ExecuteScalarAsync<long?>(
                    "select id from serials where company_id = @companyId and item_id = @item and serial_no = @s", new { companyId, item = r.ItemId, s }, tx);
                if (sid is null)
                {
                    if (def.Move != StockMove.In) throw new ErpException($"{where}: serial {s} của {r.ItemCode} chưa nhập kho.");
                    sid = await conn.ExecuteScalarAsync<long>(
                        "insert into serials(company_id, item_id, serial_no) values (@companyId, @item, @s) returning id", new { companyId, item = r.ItemId, s }, tx);
                }
                await conn.ExecuteAsync("insert into trade_line_serials(trade_line_id, serial_id, warranty_months) values (@line, @sid, @w)",
                    new { line = r.Id, sid, w = sale && r.Warranty > 0 ? r.Warranty : (int?)null }, tx);
            }
        }
    }

    /// <summary>
    /// Thay serial của một dòng tồn đầu kỳ (mặt hàng theo dõi serial; không nhiều hơn số lượng) rồi kiểm chuỗi biến động của serial cũ lẫn mới.
    /// Trả số serial đã ghi.
    /// </summary>
    internal static async Task<int> SetOpeningAsync(IDbConnection conn, IDbTransaction tx, int companyId, int openingId, IEnumerable<string?>? input, string where)
    {
        var o = await conn.QuerySingleOrDefaultAsync<(int ItemId, decimal Quantity, bool Track, string Code)>("""
            select o.item_id, o.quantity, i.track_serial, i.code from item_openings o join items i on i.id = o.item_id
            where o.id = @openingId and o.company_id = @companyId for update of o
            """, new { openingId, companyId }, tx);
        if (o.Code is null) throw new ErpException("Không tìm thấy dòng tồn đầu kỳ.", 404);
        var serials = SerialRules.Normalize(where, input);
        if (!o.Track && serials.Count > 0) throw new ErpException($"Mặt hàng {o.Code} không theo dõi serial.");
        if (serials.Count > o.Quantity) throw new ErpException($"{serials.Count} serial nhiều hơn số lượng tồn đầu kỳ {o.Quantity:0.###}.");
        var old = (await conn.QueryAsync<long>("select serial_id from opening_serials where opening_id = @openingId", new { openingId }, tx)).ToList();
        await conn.ExecuteAsync("delete from opening_serials where opening_id = @openingId", new { openingId }, tx);
        var now = new List<long>();
        foreach (var s in serials)
        {
            var sid = await conn.ExecuteScalarAsync<long>("""
                insert into serials(company_id, item_id, serial_no) values (@companyId, @item, @s)
                on conflict (company_id, item_id, serial_no) do update set serial_no = excluded.serial_no returning id
                """, new { companyId, item = o.ItemId, s }, tx);
            await conn.ExecuteAsync("insert into opening_serials(opening_id, serial_id) values (@openingId, @sid)", new { openingId, sid }, tx);
            now.Add(sid);
        }
        await EnsureAsync(conn, tx, companyId, null, old.Concat(now));
        return serials.Count;
    }

    /// <summary>
    /// Kiểm sau khi lưu / ghi sổ / bỏ ghi sổ / xoá: chứng từ đã ghi sổ — dòng hàng theo dõi serial đủ serial (số lượng nguyên); chuỗi biến động của các
    /// serial liên quan (cũ lẫn mới) hợp lệ.
    /// </summary>
    internal static async Task EnsureAsync(IDbConnection conn, IDbTransaction tx, int companyId, long? voucherId, IEnumerable<long> serialIds)
    {
        var ids = serialIds.ToHashSet();
        if (voucherId is long vid)
        {
            var h = await conn.QuerySingleOrDefaultAsync<(string Type, string Status, bool PriceOnly)>(
                "select voucher_type, status, price_only from vouchers where id = @vid", new { vid }, tx);
            if (h.Type is not null)
            {
                foreach (var id in await IdsAsync(conn, tx, vid)) ids.Add(id);
                var def = TradeTypes.Effective(TradeTypes.Get(h.Type), h.PriceOnly);
                if (h.Status == "posted")
                {
                    var lines = await conn.QueryAsync<(int LineNo, string ItemCode, string ItemType, decimal Quantity, long? DeliveryLineId, int Count)>("""
                        select t.line_no, i.code, i.item_type, t.quantity, t.delivery_line_id,
                               (select count(*) from trade_line_serials m where m.trade_line_id = t.id)::int
                        from trade_lines t join items i on i.id = t.item_id where t.voucher_id = @vid and i.track_serial order by t.line_no
                        """, new { vid }, tx);
                    foreach (var l in lines.Where(l => Moves(def, l.ItemType, l.DeliveryLineId)))
                    {
                        if (decimal.Round(l.Quantity, 0) != l.Quantity)
                            throw new ErpException($"Dòng {l.LineNo}: {l.ItemCode} theo dõi serial — số lượng phải là số nguyên.");
                        if (l.Count != l.Quantity)
                            throw new ErpException($"Dòng {l.LineNo}: {l.ItemCode} theo dõi serial — cần ghi đủ {l.Quantity:0} serial (đang có {l.Count}) trước khi ghi sổ.");
                    }
                }
            }
        }
        if (ids.Count == 0) return;
        var moves = await MovesAsync(conn, tx, ids.ToArray());
        var names = (await conn.QueryAsync<(long Id, string No, string Item)>(
            "select s.id, s.serial_no, i.code from serials s join items i on i.id = s.item_id where s.id = any(@ids)", new { ids = ids.ToArray() }, tx))
            .ToDictionary(x => x.Id);
        foreach (var id in ids.OrderBy(x => x))
        {
            var (err, _) = SerialRules.Walk($"{names[id].No} ({names[id].Item})", moves.GetValueOrDefault(id) ?? []);
            if (err is not null) throw new ErpException(err);
        }
        // Serial đang khoá kiểm tra chất lượng (158): chờ kiểm / không đạt chưa xử lý.
        await QcStore.EnsureSerialsAsync(conn, tx, ids);
    }

    /// <summary>Biến động (chứng từ đã ghi sổ + tồn đầu kỳ) của các serial; <paramref name="excludeVoucher"/>: bỏ một chứng từ (đang lập lại).</summary>
    internal static async Task<Dictionary<long, List<SerialMove>>> MovesAsync(IDbConnection conn, IDbTransaction? tx, long[] ids, long? excludeVoucher = null)
    {
        var rows = await conn.QueryAsync<MoveRow>("""
            select m.serial_id, v.posting_date::timestamp as posting_date, v.id as voucher_id, v.voucher_type, v.voucher_no, v.is_delivery,
                   t.warehouse_id, t.to_warehouse_id, v.partner_id, m.warranty_months
            from trade_line_serials m join trade_lines t on t.id = m.trade_line_id join vouchers v on v.id = t.voucher_id
            where m.serial_id = any(@ids) and v.status = 'posted' and v.id <> coalesce(@excludeVoucher, 0)
            union all
            select s.serial_id, '0001-01-01'::timestamp, 0, 'DK', '', false, o.warehouse_id, null, null, null
            from opening_serials s join item_openings o on o.id = s.opening_id where s.serial_id = any(@ids)
            """, new { ids, excludeVoucher }, tx);
        var result = new Dictionary<long, List<SerialMove>>();
        foreach (var r in rows)
        {
            SerialMove m;
            if (r.VoucherType == "DK") m = new SerialMove(DateTime.MinValue, 0, "tồn đầu kỳ", SerialMoveKind.In, r.WarehouseId, null, "DK");
            else
            {
                var def = TradeTypes.Get(r.VoucherType);
                var kind = def.Move switch { StockMove.In => SerialMoveKind.In, StockMove.Transfer => SerialMoveKind.Transfer, _ => SerialMoveKind.Out };
                var type = r.VoucherType == "XK" && r.IsDelivery ? "XKGH" : r.VoucherType == "NK" && r.IsDelivery ? "NKGH" : r.VoucherType;
                m = new SerialMove(r.PostingDate, r.VoucherId, $"{r.VoucherType} {r.VoucherNo} ngày {r.PostingDate.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture)}", kind, r.WarehouseId,
                    r.ToWarehouseId, type, r.PartnerId, r.WarrantyMonths);
            }
            if (!result.TryGetValue(r.SerialId, out var list)) result[r.SerialId] = list = [];
            list.Add(m);
        }
        return result;
    }
}
