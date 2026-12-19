using System.Data;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Truy xuất lô, thu hồi (159): sinh số lô theo mẫu của đơn vị, đồ thị lô trên chứng từ đã ghi sổ (<see cref="DbLotGraph"/>), chặn lô đang thu hồi.
/// </summary>
public static class LotStore
{
    private sealed class LotFormat
    {
        public string Prefix { get; init; } = "L";
        public string DatePart { get; init; } = "yyMM";
        public int Digits { get; init; } = 4;
    }

    /// <summary>
    /// Số lô tự sinh kế tiếp: tiền tố + phần ngày + số tự tăng (bộ đếm theo đơn vị × tiền tố + phần ngày, khoá dòng bộ đếm trong giao dịch). Bỏ qua số đã
    /// có người ghi tay trùng.
    /// </summary>
    internal static async Task<string> NextLotNoAsync(IDbConnection conn, IDbTransaction tx, int companyId, DateTime date)
    {
        var f = await conn.QuerySingleOrDefaultAsync<LotFormat>("""
            select lot_no_prefix as "Prefix", lot_no_date as "DatePart", lot_no_digits as "Digits" from company_settings where company_id = @companyId
            """, new { companyId }, tx) ?? new LotFormat();
        var period = LotNumbers.Period(f.Prefix, f.DatePart, date);
        for (var k = 0; k < 1000; k++)
        {
            var n = await conn.ExecuteScalarAsync<int>("""
                insert into lot_no_counters(company_id, period, last_no) values (@companyId, @period, 1)
                on conflict (company_id, period) do update set last_no = lot_no_counters.last_no + 1
                returning last_no
                """, new { companyId, period }, tx);
            var no = LotNumbers.Format(period, n, f.Digits);
            var taken = await conn.ExecuteScalarAsync<bool>("""
                select exists(select 1 from trade_lines t join vouchers v on v.id = t.voucher_id where v.company_id = @companyId and t.lot_no = @no)
                    or exists(select 1 from item_openings where company_id = @companyId and lot_no = @no)
                    or exists(select 1 from production_completions c join production_orders o on o.id = c.order_id where o.company_id = @companyId and c.lot_no = @no)
                """, new { companyId, no }, tx);
            if (!taken) return no;
        }
        throw new ErpException("Không sinh được số lô mới theo mẫu — đổi mẫu số lô ở Tuỳ chọn đơn vị.");
    }

    private sealed record BlockRow(string RecallNo, string Item, string Lot, string VoucherNo);

    /// <summary>
    /// Lô đang thu hồi (hồ sơ còn mở, có chặn lô): không bán (hoá đơn), giao hàng, xuất cho lệnh sản xuất / vào chi phí sản xuất (621, 154) — tính từ
    /// ngày lập hồ sơ. Trả lại nhà cung cấp, chuyển kho (cách ly), xuất khác (xuất huỷ) vẫn được. <paramref name="production"/>: phiếu xuất của lệnh lắp ráp
    /// / tháo dỡ (mọi dòng đều là đưa vào sản xuất).
    /// </summary>
    internal static async Task EnsureNotRecalledAsync(IDbConnection conn, IDbTransaction tx, int companyId, long voucherId, bool production = false)
    {
        var bad = await conn.QueryFirstOrDefaultAsync<BlockRow>("""
            select b.recall_no as "RecallNo", i.code as "Item", coalesce(s.lot_no, o.lot_no, sv.voucher_no, 'tồn đầu kỳ') as "Lot", v.voucher_no as "VoucherNo"
            from trade_lines t join vouchers v on v.id = t.voucher_id join items i on i.id = t.item_id
            join lot_recall_blocked b on b.company_id = v.company_id and (b.lot_line_id = t.source_line_id or b.lot_opening_id = t.source_opening_id)
            left join trade_lines s on s.id = t.source_line_id left join vouchers sv on sv.id = s.voucher_id
            left join item_openings o on o.id = t.source_opening_id
            where t.voucher_id = @voucherId and v.company_id = @companyId and v.posting_date >= b.recall_date and not v.price_only
              and (@production or v.voucher_type = 'HD'
                   or (v.voucher_type = 'XK' and (v.is_delivery or v.production_order_id is not null or v.header_account like '621%' or v.header_account like '154%')))
            order by t.line_no limit 1
            """, new { companyId, voucherId, production }, tx);
        if (bad is not null)
            throw new ErpException($"Lô {bad.Lot} của {bad.Item} đang thu hồi (hồ sơ {bad.RecallNo}) — không bán, giao hàng hoặc đưa vào sản xuất được. " +
                                   "Trả lại nhà cung cấp, chuyển kho cách ly hoặc xuất huỷ vẫn được.", 409);
    }

    /// <summary>
    /// Lô bán được của mặt hàng ở một kho tới ngày bán, kèm số còn bán được: bỏ lô hết hạn dùng, lô đang thu hồi, trừ phần khoá kiểm tra chất lượng
    /// (chờ kiểm / không đạt). Thứ tự: hạn dùng sớm trước, rồi nhập trước — để tự chọn lô khi lập hoá đơn bán.
    /// </summary>
    internal static Task<List<(TradeEndpoints.LotRow Lot, decimal Available)>> SellableAsync(IDbConnection conn, IDbTransaction tx, int companyId, int itemId,
        DateTime date, int warehouseId)
        => UsableAsync(conn, tx, companyId, itemId, date, warehouseId, skipExpired: true, skipRecalled: true);

    /// <summary>
    /// Lô còn xuất được ở một kho tới ngày chứng từ, trừ phần khoá kiểm tra chất lượng (mọi loại xuất đều chặn). Lô hết hạn chỉ chặn khi bán; lô đang thu hồi
    /// chặn khi bán / giao / đưa vào sản xuất (<see cref="EnsureNotRecalledAsync"/>) — xuất huỷ, trả nhà cung cấp, chuyển kho thì vẫn lấy.
    /// </summary>
    internal static async Task<List<(TradeEndpoints.LotRow Lot, decimal Available)>> UsableAsync(IDbConnection conn, IDbTransaction tx, int companyId, int itemId,
        DateTime date, int warehouseId, bool skipExpired, bool skipRecalled)
    {
        var lots = (await TradeEndpoints.LotsAsync(conn, companyId, itemId, date, null, tx))
            .Where(x => x.WarehouseId == warehouseId && (!skipExpired || x.ExpiryDate is null || x.ExpiryDate.Value.Date >= date.Date)).ToList();
        if (lots.Count == 0) return [];
        var recalled = !skipRecalled ? [] : (await conn.QueryAsync<(long? Line, int? Opening)>("""
            select lot_line_id, lot_opening_id from lot_recall_blocked where company_id = @companyId and item_id = @itemId and recall_date <= @date::date
            """, new { companyId, itemId, date }, tx)).ToHashSet();
        var hold = (await conn.QueryAsync<(long Line, decimal Qty)>("""
            select t.id, sum(h.qty) from qc_hold_moves h join qc_inspections q on q.id = h.inspection_id
            join trade_lines t on t.voucher_id = q.voucher_id and t.line_no = q.line_no
            where h.company_id = @companyId and h.item_id = @itemId and h.warehouse_id = @warehouseId group by t.id
            """, new { companyId, itemId, warehouseId }, tx)).ToDictionary(x => x.Line, x => x.Qty);
        return lots.Where(x => !recalled.Contains((x.SourceLineId, x.SourceOpeningId)))
            .Select(x => (x, Math.Min(x.Remaining, x.WarehouseRemaining - (x.SourceLineId is long sid ? hold.GetValueOrDefault(sid) : 0)))).ToList();
    }

    /// <summary>
    /// Chứng từ thuộc hồ sơ thu hồi đang mở: chứng từ nhập có lô trong phạm vi hồ sơ (theo mặt hàng + số lô, hoặc đúng dòng nhập), chứng từ bán / giao
    /// hàng đã chụp vào danh sách khách — không sửa / xoá / bỏ ghi sổ (đổi số lô, số lượng, khách làm sai hồ sơ).
    /// </summary>
    internal static async Task EnsureReceiptFreeAsync(IDbConnection conn, IDbTransaction tx, long voucherId)
    {
        var no = await conn.ExecuteScalarAsync<string?>("""
            select r.recall_no from lot_recall_lots rl join lot_recalls r on r.id = rl.recall_id
            where r.status = 'open'
              and (rl.voucher_id = @voucherId
                   or (rl.lot_no is not null and exists(select 1 from trade_lines t join vouchers v on v.id = t.voucher_id
                                                        where t.voucher_id = @voucherId and v.company_id = r.company_id and v.voucher_type = any(@types)
                                                          and t.item_id = rl.item_id and t.lot_no = rl.lot_no)))
            union all
            select r.recall_no from lot_recall_customers c join lot_recalls r on r.id = c.recall_id where r.status = 'open' and c.voucher_id = @voucherId
            limit 1
            """, new { voucherId, types = TradeTypes.LotTypes }, tx);
        if (no is not null)
            throw new ErpException($"Chứng từ thuộc hồ sơ thu hồi {no} đang mở (lô nhập / lần bán trong hồ sơ) — không sửa, xoá hoặc bỏ ghi sổ được đến khi đóng hồ sơ.", 409);
    }

    /// <summary>Dòng tồn đầu kỳ là lô thuộc hồ sơ thu hồi đang mở: không sửa / xoá.</summary>
    internal static async Task EnsureOpeningFreeAsync(IDbConnection conn, IDbTransaction? tx, int companyId, int itemId, int openingId)
    {
        var no = await conn.ExecuteScalarAsync<string?>("""
            select r.recall_no from lot_recall_lots rl join lot_recalls r on r.id = rl.recall_id
            join item_openings o on o.id = @openingId and o.company_id = r.company_id
            where r.company_id = @companyId and r.status = 'open' and (rl.opening_id = o.id or (rl.lot_no is not null and rl.item_id = o.item_id and rl.lot_no = o.lot_no))
            limit 1
            """, new { companyId, itemId, openingId }, tx);
        if (no is not null) throw new ErpException($"Lô tồn đầu kỳ thuộc hồ sơ thu hồi {no} đang mở — không sửa, xoá được đến khi đóng hồ sơ.", 409);
    }

    /// <summary>Tồn hiện tại của các lô đang bị chặn (mặt hàng, kho) — trừ khỏi tồn dùng được khi xét khả năng đáp ứng đơn bán / hoạch định.</summary>
    internal static async Task<List<(int ItemId, int WarehouseId, decimal Quantity)>> BlockedStockAsync(IDbConnection conn, IDbTransaction? tx, int companyId)
        => (await conn.QueryAsync<(int, int, decimal)>("""
            select m.item_id, m.warehouse_id, sum(m.quantity) from lot_moves m
            where m.company_id = @companyId and exists(select 1 from lot_recall_blocked b where b.company_id = m.company_id
                                                      and (b.lot_line_id = m.lot_line_id or b.lot_opening_id = m.lot_opening_id))
            group by m.item_id, m.warehouse_id having sum(m.quantity) > 0
            """, new { companyId }, tx)).ToList();

    // ---------------------------------------------------------------- thông tin lô

    public sealed record LotInfo(long? LineId, int? OpeningId, int ItemId, string ItemCode, string ItemName, string Unit, string? LotNo, string Label,
        string? VoucherType, string? VoucherNo, long? VoucherId, int? LineNo, DateTime Date, DateTime? ExpiryDate, decimal Quantity, int? WarehouseId,
        string? WarehouseCode, int? PartnerId, string? PartnerCode, string? PartnerName, string Origin, string? OriginRef)
    {
        public string Key => LineId is long l ? $"L{l}" : $"O{OpeningId}";
    }

    /// <summary>
    /// Thông tin các lô: nguồn gốc purchase (hoá đơn mua), receipt (nhập từ nhà cung cấp), production (thành phẩm — tính giá thành), assembly (lắp ráp /
    /// tháo dỡ), return (khách trả lại), opening (tồn đầu kỳ), other (nhập khác: kiểm kê thừa…).
    /// </summary>
    internal static async Task<Dictionary<string, LotInfo>> InfoAsync(IDbConnection conn, IDbTransaction? tx, int companyId, IEnumerable<LotNode> nodes)
    {
        var list = nodes.ToList();
        var lids = list.Select(n => n.LineId).OfType<long>().Distinct().ToArray();
        var oids = list.Select(n => n.OpeningId).OfType<int>().Distinct().ToArray();
        var rows = await conn.QueryAsync<LotInfo>("""
            select t.id as "LineId", null::int as "OpeningId", t.item_id as "ItemId", i.code as "ItemCode", i.name as "ItemName", i.unit as "Unit",
                   t.lot_no as "LotNo", coalesce(t.lot_no, v.voucher_no) as "Label", v.voucher_type as "VoucherType", v.voucher_no as "VoucherNo",
                   v.id as "VoucherId", t.line_no as "LineNo", v.posting_date::timestamp as "Date", t.expiry_date::timestamp as "ExpiryDate",
                   t.quantity as "Quantity", t.warehouse_id as "WarehouseId", w.code as "WarehouseCode", v.partner_id as "PartnerId",
                   p.code as "PartnerCode", p.name as "PartnerName",
                   case when v.voucher_type = 'MH' then 'purchase' when v.voucher_type = 'TL' then 'return'
                        when t.completion_id is not null or pj.id is not null then 'production' when ao.id is not null then 'assembly'
                        when sr.id is not null then 'subcontract'
                        when v.partner_id is not null then 'receipt' else 'other' end as "Origin",
                   coalesce(po.code, ao.order_no, so.order_no, case when pj.id is not null then 'Tính giá thành tháng ' || lpad(pj.month::text, 2, '0') || '/' || pj.year end) as "OriginRef"
            from trade_lines t join vouchers v on v.id = t.voucher_id join items i on i.id = t.item_id
            left join warehouses w on w.id = t.warehouse_id left join partners p on p.id = v.partner_id
            left join production_completions c on c.id = t.completion_id left join production_orders po on po.id = c.order_id
            left join period_jobs pj on pj.voucher2_id = v.id and pj.job = 'costing'
            left join assembly_orders ao on ao.in_voucher_id = v.id
            left join subcontract_receipts sr on sr.in_voucher_id = v.id left join subcontract_orders so on so.id = sr.order_id
            where t.id = any(@lids) and v.company_id = @companyId
            union all
            select null, o.id, o.item_id, i.code, i.name, i.unit, o.lot_no, coalesce(o.lot_no, 'Tồn đầu kỳ'), null, null, null, null,
                   coalesce(o.lot_date, c.start_date)::timestamp, o.expiry_date::timestamp, o.quantity, o.warehouse_id, w.code, null, null, null, 'opening', null
            from item_openings o join items i on i.id = o.item_id join companies c on c.id = o.company_id left join warehouses w on w.id = o.warehouse_id
            where o.id = any(@oids) and o.company_id = @companyId
            """, new { companyId, lids, oids }, tx);
        return rows.ToDictionary(r => r.Key);
    }

    /// <summary>Tồn hiện tại của từng lô theo kho (nhập lô + chuyển kho mang lô − xuất chỉ ra lô; xuất nháp đã giữ chỗ).</summary>
    internal static async Task<ILookup<string, (int WarehouseId, string WarehouseCode, decimal Quantity)>> StockAsync(IDbConnection conn, IDbTransaction? tx,
        int companyId, IEnumerable<LotNode> nodes)
    {
        var list = nodes.ToList();
        var lids = list.Select(n => n.LineId).OfType<long>().Distinct().ToArray();
        var oids = list.Select(n => n.OpeningId).OfType<int>().Distinct().ToArray();
        var rows = await conn.QueryAsync<(long? L, int? O, int Wh, string Code, decimal Q)>("""
            select m.lot_line_id, m.lot_opening_id, m.warehouse_id, w.code, sum(m.quantity)
            from lot_moves m join warehouses w on w.id = m.warehouse_id
            where m.company_id = @companyId and (m.lot_line_id = any(@lids) or m.lot_opening_id = any(@oids))
            group by m.lot_line_id, m.lot_opening_id, m.warehouse_id, w.code having sum(m.quantity) <> 0
            """, new { companyId, lids, oids }, tx);
        return rows.ToLookup(r => r.L is long l ? $"L{l}" : $"O{r.O}", r => (r.Wh, r.Code, r.Q));
    }

    /// <summary>Lô gốc theo mặt hàng + số lô (mọi dòng nhập đã ghi sổ / tồn đầu kỳ cùng số lô); số lô trống = theo số chứng từ nhập (hàng đích danh cũ).</summary>
    internal static async Task<List<LotNode>> FindAsync(IDbConnection conn, IDbTransaction? tx, int companyId, int itemId, string lot)
    {
        var rows = await conn.QueryAsync<(long? L, int? O)>("""
            select t.id, null::int from trade_lines t join vouchers v on v.id = t.voucher_id
            where v.company_id = @companyId and v.status = 'posted' and not v.price_only and v.voucher_type = any(@types) and t.item_id = @itemId
              and t.warehouse_id is not null and t.quantity > 0 and (t.lot_no = @lot or (t.lot_no is null and v.voucher_no = @lot))
            union all
            select null, o.id from item_openings o where o.company_id = @companyId and o.item_id = @itemId and o.quantity > 0
              and (o.lot_no = @lot or (o.lot_no is null and @lot = 'Tồn đầu kỳ'))
            """, new { companyId, itemId, lot, types = TradeTypes.LotTypes }, tx);
        return rows.Select(r => r.L is long l ? LotNode.Line(l) : LotNode.Opening(r.O!.Value)).ToList();
    }
}

/// <summary>Đồ thị lô trên chứng từ đã ghi sổ của đơn vị (truy xuất xuôi / ngược — <see cref="LotTrace"/>).</summary>
public sealed class DbLotGraph(IDbConnection conn, IDbTransaction? tx, int companyId) : ILotGraph
{
    private static (long[] Lids, int[] Oids) Split(IEnumerable<LotNode> nodes)
    {
        var list = nodes.ToList();
        return (list.Select(n => n.LineId).OfType<long>().Distinct().ToArray(), list.Select(n => n.OpeningId).OfType<int>().Distinct().ToArray());
    }

    private static LotNode Node(long? l, int? o) => l is long x ? LotNode.Line(x) : LotNode.Opening(o!.Value);

    public async Task<IReadOnlyList<LotNode>> SameLotAsync(IReadOnlyCollection<LotNode> nodes)
    {
        if (nodes.Count == 0) return [];
        var (lids, oids) = Split(nodes);
        var rows = await conn.QueryAsync<(long? L, int? O)>("""
            with n as (
                select t.item_id, t.lot_no from trade_lines t where t.id = any(@lids) and t.lot_no is not null
                union
                select o.item_id, o.lot_no from item_openings o where o.id = any(@oids) and o.lot_no is not null
            )
            select t.id, null::int from trade_lines t join vouchers v on v.id = t.voucher_id join n on n.item_id = t.item_id and n.lot_no = t.lot_no
            where v.company_id = @companyId and v.status = 'posted' and not v.price_only and v.voucher_type = any(@types)
              and t.warehouse_id is not null and t.quantity > 0
            union
            select null, o.id from item_openings o join n on n.item_id = o.item_id and n.lot_no = o.lot_no where o.company_id = @companyId and o.quantity > 0
            """, new { companyId, lids, oids, types = TradeTypes.LotTypes }, tx);
        return nodes.Concat(rows.Select(r => Node(r.L, r.O))).DistinctBy(n => n.Key).ToList();
    }

    private sealed record UseRow(long LineId, long? SrcLine, int? SrcOpening, string Kind, long VoucherId, string VoucherType, string VoucherNo, int LineNo,
        DateTime Date, decimal Quantity, int? PartnerId, string? Ref);

    public async Task<IReadOnlyList<LotUse>> UsesAsync(IReadOnlyCollection<LotNode> nodes)
    {
        if (nodes.Count == 0) return [];
        var (lids, oids) = Split(nodes);
        var rows = await conn.QueryAsync<UseRow>("""
            select t.id as "LineId", t.source_line_id as "SrcLine", t.source_opening_id as "SrcOpening",
                   case when v.voucher_type = 'HD' then 'sale' when v.voucher_type = 'TM' then 'return_supplier' when v.voucher_type = 'CK' then 'transfer'
                        when v.is_delivery then 'delivery' when v.production_order_id is not null then 'production' when ao.id is not null then 'assembly'
                        when v.subcontract_order_id is not null then 'subcontract'
                        when v.header_account like '621%' or v.header_account like '154%' then 'job' else 'other' end as "Kind",
                   v.id as "VoucherId", v.voucher_type as "VoucherType", v.voucher_no as "VoucherNo", t.line_no as "LineNo",
                   v.posting_date::timestamp as "Date", t.quantity as "Quantity", v.partner_id as "PartnerId",
                   coalesce(po.code, ao.order_no, sco.order_no, j.code) as "Ref"
            from trade_lines t join vouchers v on v.id = t.voucher_id
            left join production_orders po on po.id = v.production_order_id
            left join assembly_orders ao on ao.out_voucher_id = v.id
            left join subcontract_orders sco on sco.id = v.subcontract_order_id
            left join jobs j on j.id = t.job_id
            where v.company_id = @companyId and v.status = 'posted' and not v.price_only and v.voucher_type in ('HD', 'XK', 'TM', 'CK')
              and (t.source_line_id = any(@lids) or t.source_opening_id = any(@oids))
            order by v.posting_date, v.id, t.line_no
            """, new { companyId, lids, oids }, tx);
        return rows.Select(r => new LotUse(r.LineId, Node(r.SrcLine, r.SrcOpening), r.Kind, r.VoucherId, r.VoucherType, r.VoucherNo, r.LineNo, r.Date,
            r.Quantity, r.PartnerId, r.Ref)).ToList();
    }

    public async Task<IReadOnlyList<LotLink>> ProductsAsync(IReadOnlyCollection<LotUse> uses)
    {
        if (uses.Count == 0) return [];
        var byLine = uses.ToDictionary(u => u.LineId);
        var ids = byLine.Keys.ToArray();
        // Lệnh sản xuất: lô thành phẩm của các lần báo hoàn thành của lệnh. Lắp ráp / tháo dỡ: dòng phiếu nhập của lệnh. Chi phí sản xuất (621 / 154) và
        // phiếu xuất của lệnh: thêm thành phẩm tính giá thành cùng tháng (cùng vụ việc) không gắn lần hoàn thành.
        var rows = await conn.QueryAsync<(long Use, long Child, string Kind, string? Via)>("""
            select u.id, t.id, 'production', po.code
            from trade_lines u join vouchers uv on uv.id = u.voucher_id join production_orders po on po.id = uv.production_order_id
            join production_completions c on c.order_id = po.id
            join trade_lines t on t.completion_id = c.id join vouchers v on v.id = t.voucher_id and v.status = 'posted'
            where u.id = any(@ids) and uv.voucher_type = 'XK'
            union all
            select u.id, t.id, 'assembly', ao.order_no
            from trade_lines u join assembly_orders ao on ao.out_voucher_id = u.voucher_id
            join trade_lines t on t.voucher_id = ao.in_voucher_id join vouchers v on v.id = t.voucher_id and v.status = 'posted'
            where u.id = any(@ids)
            union all
            select u.id, t.id, 'subcontract', so.order_no
            from trade_lines u join subcontract_receipts r on r.out_voucher_id = u.voucher_id join subcontract_orders so on so.id = r.order_id
            join subcontract_receipt_lines rl on rl.receipt_id = r.id join subcontract_receipt_materials m on m.receipt_line_id = rl.id and m.line_no = u.line_no
            join trade_lines t on t.voucher_id = r.in_voucher_id and t.line_no = rl.line_no join vouchers v on v.id = t.voucher_id and v.status = 'posted'
            where u.id = any(@ids)
            union all
            select u.id, t.id, 'job', 'Tính giá thành tháng ' || lpad(pj.month::text, 2, '0') || '/' || pj.year
            from trade_lines u join vouchers uv on uv.id = u.voucher_id
            join period_jobs pj on pj.company_id = uv.company_id and pj.job = 'costing'
                 and pj.year = extract(year from uv.posting_date)::int and pj.month = extract(month from uv.posting_date)::int
            join trade_lines t on t.voucher_id = pj.voucher2_id and t.completion_id is null and (u.job_id is null or t.job_id = u.job_id)
            join vouchers v on v.id = t.voucher_id and v.status = 'posted'
            where u.id = any(@ids) and uv.voucher_type = 'XK' and not exists(select 1 from assembly_orders a where a.out_voucher_id = uv.id)
              and uv.subcontract_order_id is null
              and (uv.production_order_id is not null or uv.header_account like '621%' or uv.header_account like '154%')
            """, new { ids }, tx);
        return rows.Select(r => new LotLink(byLine[r.Use].From, LotNode.Line(r.Child), r.Kind, r.Via, r.Use)).ToList();
    }

    public async Task<IReadOnlyList<LotReturn>> ReturnsAsync(IReadOnlyCollection<LotUse> sales)
    {
        if (sales.Count == 0) return [];
        var ids = sales.Select(s => s.LineId).ToArray();
        var rows = await conn.QueryAsync<(long Sale, long Ret, decimal Q)>("""
            select h.id, r.id, r.quantity
            from trade_lines r join vouchers rv on rv.id = r.voucher_id and (rv.voucher_type = 'TL' or rv.voucher_type = 'NK' and rv.is_delivery) and rv.status = 'posted' and not rv.price_only
            join trade_lines h on h.id = r.source_line_id
            where h.id = any(@ids) and r.warehouse_id is not null
            union all
            select h.delivery_line_id, r.id, r.quantity
            from trade_lines r join vouchers rv on rv.id = r.voucher_id and (rv.voucher_type = 'TL' or rv.voucher_type = 'NK' and rv.is_delivery) and rv.status = 'posted' and not rv.price_only
            join trade_lines h on h.id = r.source_line_id
            where h.delivery_line_id = any(@ids) and r.warehouse_id is not null
            """, new { ids }, tx);
        return rows.Select(r => new LotReturn(r.Sale, LotNode.Line(r.Ret), r.Q)).ToList();
    }

    public async Task<IReadOnlyList<LotLink>> ParentsAsync(IReadOnlyCollection<LotNode> nodes)
    {
        var lids = nodes.Select(n => n.LineId).OfType<long>().Distinct().ToArray();
        if (lids.Length == 0) return [];
        var rows = await conn.QueryAsync<(long Child, long? L, int? O, string Kind, string? Via, long Use)>("""
            select t.id, x.source_line_id, x.source_opening_id, 'production', po.code, x.id
            from trade_lines t join production_completions c on c.id = t.completion_id join production_orders po on po.id = c.order_id
            join vouchers xv on xv.production_order_id = po.id and xv.voucher_type = 'XK' and xv.status = 'posted'
            join trade_lines x on x.voucher_id = xv.id
            where t.id = any(@lids) and (x.source_line_id is not null or x.source_opening_id is not null)
            union all
            select t.id, x.source_line_id, x.source_opening_id, 'assembly', ao.order_no, x.id
            from trade_lines t join assembly_orders ao on ao.in_voucher_id = t.voucher_id
            join trade_lines x on x.voucher_id = ao.out_voucher_id join vouchers xv on xv.id = x.voucher_id and xv.status = 'posted'
            where t.id = any(@lids) and (x.source_line_id is not null or x.source_opening_id is not null)
            union all
            select t.id, x.source_line_id, x.source_opening_id, 'subcontract', so.order_no, x.id
            from trade_lines t join subcontract_receipts r on r.in_voucher_id = t.voucher_id join subcontract_orders so on so.id = r.order_id
            join subcontract_receipt_lines rl on rl.receipt_id = r.id and rl.line_no = t.line_no join subcontract_receipt_materials m on m.receipt_line_id = rl.id
            join trade_lines x on x.voucher_id = r.out_voucher_id and x.line_no = m.line_no join vouchers xv on xv.id = x.voucher_id and xv.status = 'posted'
            where t.id = any(@lids) and (x.source_line_id is not null or x.source_opening_id is not null)
            union all
            select t.id, x.source_line_id, x.source_opening_id, 'job', 'Tính giá thành tháng ' || lpad(pj.month::text, 2, '0') || '/' || pj.year, x.id
            from trade_lines t join period_jobs pj on pj.voucher2_id = t.voucher_id and pj.job = 'costing'
            join vouchers xv on xv.company_id = pj.company_id and xv.voucher_type = 'XK' and xv.status = 'posted'
                 and extract(year from xv.posting_date)::int = pj.year and extract(month from xv.posting_date)::int = pj.month
                 and not exists(select 1 from assembly_orders a where a.out_voucher_id = xv.id) and xv.subcontract_order_id is null
            join trade_lines x on x.voucher_id = xv.id and (x.job_id is null or x.job_id = t.job_id)
                 and (xv.production_order_id is not null or xv.header_account like '621%' or xv.header_account like '154%')
            where t.id = any(@lids) and t.completion_id is null and (x.source_line_id is not null or x.source_opening_id is not null)
            union all
            select t.id, coalesce(h.source_line_id, d.source_line_id), coalesce(h.source_opening_id, d.source_opening_id), 'return', hv.voucher_no, h.id
            from trade_lines t join vouchers tv on tv.id = t.voucher_id and (tv.voucher_type = 'TL' or tv.voucher_type = 'NK' and tv.is_delivery)
            join trade_lines h on h.id = t.source_line_id join vouchers hv on hv.id = h.voucher_id
            left join trade_lines d on d.id = h.delivery_line_id
            where t.id = any(@lids)
              and (coalesce(h.source_line_id, d.source_line_id) is not null or coalesce(h.source_opening_id, d.source_opening_id) is not null)
            """, new { lids }, tx);
        return rows.Select(r => new LotLink(Node(r.L, r.O), LotNode.Line(r.Child), r.Kind, r.Via, r.Use)).ToList();
    }
}
