using System.Data;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record RecallInput(int ItemId, string? Lot, DateTime RecallDate, string? Reason, string? Description, bool BlockLots = true);
public sealed record RecallUpdateInput(string? Reason, string? Description, bool BlockLots);
public sealed record RecallLotInput(bool Included);
public sealed record RecallCustomerInput(string? Status, DateTime? NotifiedDate, string? Contact, string? Note);
public sealed record RecallCloseInput(DateTime ClosedDate, string? Note, bool Release = false);

/// <summary>
/// Truy xuất lô (159): tìm lô, truy xuôi (lô → các lần xuất → thành phẩm dùng lô → khách hàng, hàng khách trả lại) và truy ngược (lô → lô NVL / linh kiện
/// → nhà cung cấp) trên chứng từ đã ghi sổ. Hồ sơ thu hồi: chụp kết quả truy xuôi (lô liên quan, khách đã nhận hàng), chặn lô (không bán / giao / đưa
/// vào sản xuất từ ngày lập hồ sơ), theo dõi từng khách (đã thông báo / đã thu hồi — số trả lại lấy từ phiếu hàng bán trả lại), đóng hồ sơ.
/// </summary>
public static class LotEndpoints
{
    private sealed record RecallHead(int Id, string RecallNo, DateTime RecallDate, int ItemId, string LotNo, string Status, bool BlockLots);

    private sealed record LotRow(long? LineId, int? OpeningId, int ItemId, string? LotNo, string Relation, int Depth);

    private static string? Clean(string? s, int max)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var t = s.Trim();
        return t.Length <= max ? t : throw new ErpException($"Tối đa {max} ký tự.");
    }

    /// <summary>Dòng nhập / tồn đầu kỳ thuộc các lô của hồ sơ (lô theo mặt hàng + số lô, hoặc đúng dòng nhập / dòng tồn đầu kỳ khi lô không có số lô).</summary>
    private const string RecallLotLines = """
        select rl.recall_id, rl.id as rl_id, t.id as lid, null::int as oid
        from lot_recall_lots rl join lot_recalls r on r.id = rl.recall_id
        join trade_lines t on t.item_id = rl.item_id and ((rl.lot_no is not null and t.lot_no = rl.lot_no) or (rl.voucher_id = t.voucher_id and rl.line_no = t.line_no))
        join vouchers v on v.id = t.voucher_id and v.company_id = r.company_id and v.voucher_type in ('MH', 'NK', 'TL') and v.status = 'posted' and not v.price_only
        where rl.recall_id = any(@ids) and t.warehouse_id is not null
        union
        select rl.recall_id, rl.id, null::bigint, o.id
        from lot_recall_lots rl join lot_recalls r on r.id = rl.recall_id
        join item_openings o on o.company_id = r.company_id and o.item_id = rl.item_id and ((rl.lot_no is not null and o.lot_no = rl.lot_no) or rl.opening_id = o.id)
        where rl.recall_id = any(@ids)
        """;

    /// <summary>Số khách hàng đã trả lại theo dòng bán / giao hàng (phiếu hàng bán trả lại đã ghi sổ chỉ ra dòng bán, hoặc dòng hoá đơn của phiếu giao).</summary>
    private const string CustomerReturns = """
        select c.id as cid, coalesce(sum(r.quantity), 0) as returned, string_agg(distinct rv.voucher_no, ', ') as return_nos
        from lot_recall_customers c
        join trade_lines h on h.voucher_id = c.voucher_id and h.line_no = c.line_no
        join trade_lines r on r.source_line_id = h.id or exists(select 1 from trade_lines hh where hh.id = r.source_line_id and hh.delivery_line_id = h.id)
        join vouchers rv on rv.id = r.voucher_id and (rv.voucher_type = 'TL' or rv.voucher_type = 'NK' and rv.is_delivery) and rv.status = 'posted' and not rv.price_only
        where c.recall_id = any(@ids) and r.warehouse_id is not null
        group by c.id
        """;

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/lots").RequireAuthorization().CompanyScope();

        // Danh sách lô của mặt hàng (để chọn khi truy xuất / lập hồ sơ thu hồi): số lô (lô không có số lô — theo số chứng từ nhập, tồn đầu kỳ).
        g.MapGet("/search", async (HttpContext ctx, Db db, int? itemId, string? q) =>
        {
            var companyId = ctx.CompanyId();
            var like = string.IsNullOrWhiteSpace(q) ? null : $"%{q.Trim()}%";
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                with l as (
                    select t.item_id, coalesce(t.lot_no, v.voucher_no) as lot, t.lot_no, v.posting_date as d, t.expiry_date, t.quantity, t.id as lid, null::int as oid
                    from trade_lines t join vouchers v on v.id = t.voucher_id join items i on i.id = t.item_id
                    where v.company_id = @companyId and v.status = 'posted' and not v.price_only and v.voucher_type = any(@types) and t.warehouse_id is not null
                      and t.quantity > 0 and (t.lot_no is not null or i.cost_method = 'specific' or i.track_lot)
                      and (@itemId::int is null or t.item_id = @itemId)
                    union all
                    select o.item_id, coalesce(o.lot_no, 'Tồn đầu kỳ'), o.lot_no, coalesce(o.lot_date, c.start_date), o.expiry_date, o.quantity, null, o.id
                    from item_openings o join items i on i.id = o.item_id join companies c on c.id = o.company_id
                    where o.company_id = @companyId and o.quantity > 0 and (o.lot_no is not null or i.cost_method = 'specific' or i.track_lot)
                      and (@itemId::int is null or o.item_id = @itemId)
                ), s as (
                    select l.item_id, l.lot, coalesce(sum(m.quantity), 0) as stock
                    from l join lot_moves m on (m.lot_line_id = l.lid or m.lot_opening_id = l.oid) and m.company_id = @companyId
                    group by l.item_id, l.lot
                )
                select l.item_id, i.code as item_code, i.name as item_name, i.unit, l.lot, max(l.lot_no) as lot_no, min(l.d)::timestamp as first_date,
                       min(l.expiry_date)::timestamp as expiry_date, sum(l.quantity) as received, coalesce(max(s.stock), 0) as stock,
                       exists(select 1 from lot_recall_blocked b where b.company_id = @companyId and b.item_id = l.item_id
                              and (b.lot_line_id = any(array_agg(l.lid)) or b.lot_opening_id = any(array_agg(l.oid)))) as blocked
                from l join items i on i.id = l.item_id left join s on s.item_id = l.item_id and s.lot = l.lot
                where @like::text is null or l.lot ilike @like or i.code ilike @like or i.name ilike @like
                group by l.item_id, i.code, i.name, i.unit, l.lot
                order by i.code, min(l.d) desc, l.lot
                limit 500
                """, new { companyId, itemId, like, types = TradeTypes.LotTypes }));
        }).RequireAnyPerm(Perm.ReportView, Perm.VoucherView);   // màn Thu hồi (quyền xem chứng từ) chọn lô cũng dùng

        g.MapGet("/trace", async (HttpContext ctx, Db db, int itemId, string lot, string? direction) =>
        {
            var companyId = ctx.CompanyId();
            var dir = direction ?? "forward";
            if (dir is not ("forward" or "backward")) throw new ErpException("Hướng truy xuất là forward (xuôi) hoặc backward (ngược).");
            await using var conn = await db.OpenAsync();
            return Results.Ok(await TraceAsync(conn, null, companyId, itemId, lot, dir == "forward"));
        }).RequireAnyPerm(Perm.ReportView, Perm.VoucherView);

        MapRecalls(g);
    }

    // ================================================================ truy xuất

    private static async Task<object> TraceAsync(IDbConnection conn, IDbTransaction? tx, int companyId, int itemId, string lot, bool forward)
    {
        var lotLabel = lot.Trim();
        var roots = await LotStore.FindAsync(conn, tx, companyId, itemId, lotLabel);
        if (roots.Count == 0) throw new ErpException($"Không tìm thấy lô \"{lotLabel}\" của mặt hàng (chỉ xét chứng từ nhập đã ghi sổ, tồn đầu kỳ).", 404);
        var graph = new DbLotGraph(conn, tx, companyId);
        var r = forward ? await LotTrace.ForwardAsync(graph, roots) : await LotTrace.BackwardAsync(graph, roots);
        var nodes = r.Nodes.Values.Select(n => n.Node).ToList();
        var info = await LotStore.InfoAsync(conn, tx, companyId, nodes);
        var stock = await LotStore.StockAsync(conn, tx, companyId, nodes);
        var blocked = (await conn.QueryAsync<(long? L, int? O, string No)>("""
            select lot_line_id, lot_opening_id, recall_no from lot_recall_blocked where company_id = @companyId
            """, new { companyId }, tx)).ToLookup(b => b.L is long l ? $"L{l}" : $"O{b.O}", b => b.No);
        var partnerIds = r.Uses.Select(u => u.PartnerId).Concat(info.Values.Select(i => i.PartnerId)).OfType<int>().Distinct().ToArray();
        var partners = (await conn.QueryAsync<(int Id, string Code, string Name)>(
            "select id, code, name from partners where id = any(@partnerIds) and company_id = @companyId", new { partnerIds, companyId }, tx)).ToDictionary(p => p.Id);

        // Lô hiển thị = mặt hàng × số lô (lô không có số lô: từng dòng nhập / dòng tồn đầu kỳ).
        string LotKey(LotStore.LotInfo i) => $"{i.ItemId}|{i.LotNo ?? i.Key}";
        var nodeOut = r.Nodes.Values.Where(n => info.ContainsKey(n.Node.Key)).Select(n =>
        {
            var i = info[n.Node.Key];
            var st = stock[n.Node.Key].ToList();
            return new
            {
                key = n.Node.Key, lot_key = LotKey(i), relation = n.Relation, depth = n.Depth, item_id = i.ItemId, item_code = i.ItemCode, item_name = i.ItemName,
                unit = i.Unit, lot = i.Label, lot_no = i.LotNo, origin = i.Origin, origin_ref = i.OriginRef, voucher_id = i.VoucherId, voucher_type = i.VoucherType,
                voucher_no = i.VoucherNo, date = i.Date, expiry_date = i.ExpiryDate, quantity = i.Quantity, warehouse_code = i.WarehouseCode,
                partner_code = i.PartnerCode, partner_name = i.PartnerName,
                stock = st.Sum(s => s.Quantity), stock_by_warehouse = st.Select(s => new { warehouse_code = s.WarehouseCode, quantity = s.Quantity }).ToList(),
                recall_nos = blocked[n.Node.Key].Distinct().ToList(),
            };
        }).OrderBy(n => n.depth).ThenBy(n => n.item_code).ThenBy(n => n.date).ToList();
        var lots = nodeOut.GroupBy(n => n.lot_key).Select(gr =>
        {
            var f = gr.OrderBy(x => x.depth).ThenBy(x => x.date).First();
            return new
            {
                lot_key = gr.Key, f.relation, f.depth, f.item_id, f.item_code, f.item_name, f.unit, f.lot, f.lot_no,
                origins = gr.Select(x => x.origin).Distinct().ToList(), origin_refs = gr.Select(x => x.origin_ref).OfType<string>().Distinct().ToList(),
                first_date = gr.Min(x => x.date), expiry_date = gr.Min(x => x.expiry_date), received = gr.Sum(x => x.quantity), stock = gr.Sum(x => x.stock),
                receipts = gr.Count(), recall_nos = gr.SelectMany(x => x.recall_nos).Distinct().ToList(),
            };
        }).OrderBy(l => l.depth).ThenBy(l => l.item_code).ThenBy(l => l.first_date).ToList();

        string? LotOf(LotNode n) => info.TryGetValue(n.Key, out var i) ? LotKey(i) : null;
        var returnedBySale = r.Returns.GroupBy(x => x.SaleLineId).ToDictionary(x => x.Key, x => x.Sum(y => y.Quantity));
        var uses = r.Uses.Select(u =>
        {
            var i = info.GetValueOrDefault(u.From.Key);
            var p = u.PartnerId is int pid ? partners.GetValueOrDefault(pid) : default;
            return new
            {
                line_id = u.LineId, from_key = u.From.Key, lot_key = LotOf(u.From), item_code = i?.ItemCode, item_name = i?.ItemName, lot = i?.Label, kind = u.Kind,
                voucher_id = u.VoucherId, voucher_type = u.VoucherType, voucher_no = u.VoucherNo, line_no = u.LineNo, date = u.Date, quantity = u.Quantity,
                partner_code = p.Code, partner_name = p.Name, @ref = u.Ref, returned = returnedBySale.GetValueOrDefault(u.LineId),
            };
        }).ToList();
        var links = r.Links.Select(l => new
        {
            parent_key = l.Parent.Key, child_key = l.Child.Key, parent_lot = LotOf(l.Parent), child_lot = LotOf(l.Child), kind = l.Kind, via = l.Via,
        }).Where(l => l.parent_lot != l.child_lot).DistinctBy(l => (l.parent_lot, l.child_lot, l.kind)).ToList();

        var customers = LotTrace.Customers(r).Select(c =>
        {
            var i = info.GetValueOrDefault(c.Sale.From.Key);
            var p = c.Sale.PartnerId is int pid ? partners.GetValueOrDefault(pid) : default;
            return new
            {
                partner_id = c.Sale.PartnerId, partner_code = p.Code, partner_name = p.Name, voucher_id = c.Sale.VoucherId, voucher_type = c.Sale.VoucherType,
                voucher_no = c.Sale.VoucherNo, date = c.Sale.Date, item_code = i?.ItemCode, item_name = i?.ItemName, lot = i?.Label, quantity = c.Sale.Quantity,
                returned = c.Returned,
            };
        }).ToList();

        // Truy ngược: nhà cung cấp của lô nguồn; NVL / linh kiện xuất cho sản xuất không chỉ ra lô (không theo dõi lô) — không truy tiếp được.
        var suppliers = forward ? [] : nodeOut.Where(n => n.origin is "purchase" or "receipt" or "opening" or "subcontract").Select(n => new
        {
            n.item_code, n.item_name, n.lot, n.origin, n.voucher_id, n.voucher_type, n.voucher_no, n.date, n.quantity, n.partner_code, n.partner_name, n.expiry_date,
        }).ToList();
        var unlinked = forward ? [] : (await conn.QueryAsync("""
            with n as (select unnest(@lids::bigint[]) as id),
            x as (
                select x.item_id, x.quantity, xv.voucher_no
                from n join trade_lines t on t.id = n.id join production_completions c on c.id = t.completion_id
                join vouchers xv on xv.production_order_id = c.order_id and xv.voucher_type = 'XK' and xv.status = 'posted'
                join trade_lines x on x.voucher_id = xv.id
                where x.source_line_id is null and x.source_opening_id is null
                union all
                select x.item_id, x.quantity, xv.voucher_no
                from n join trade_lines t on t.id = n.id join assembly_orders ao on ao.in_voucher_id = t.voucher_id
                join trade_lines x on x.voucher_id = ao.out_voucher_id join vouchers xv on xv.id = x.voucher_id and xv.status = 'posted'
                where x.source_line_id is null and x.source_opening_id is null
                union all
                select x.item_id, x.quantity, xv.voucher_no
                from n join trade_lines t on t.id = n.id join subcontract_receipts r on r.in_voucher_id = t.voucher_id
                join subcontract_receipt_lines rl on rl.receipt_id = r.id and rl.line_no = t.line_no join subcontract_receipt_materials m on m.receipt_line_id = rl.id
                join trade_lines x on x.voucher_id = r.out_voucher_id and x.line_no = m.line_no join vouchers xv on xv.id = x.voucher_id and xv.status = 'posted'
                where x.source_line_id is null and x.source_opening_id is null
                union all
                select x.item_id, x.quantity, xv.voucher_no
                from n join trade_lines t on t.id = n.id join period_jobs pj on pj.voucher2_id = t.voucher_id and pj.job = 'costing'
                join vouchers xv on xv.company_id = pj.company_id and xv.voucher_type = 'XK' and xv.status = 'posted'
                     and extract(year from xv.posting_date)::int = pj.year and extract(month from xv.posting_date)::int = pj.month
                     and not exists(select 1 from assembly_orders a where a.out_voucher_id = xv.id) and xv.subcontract_order_id is null
                join trade_lines x on x.voucher_id = xv.id and (x.job_id is null or x.job_id = t.job_id)
                     and (xv.production_order_id is not null or xv.header_account like '621%' or xv.header_account like '154%')
                where t.completion_id is null and x.source_line_id is null and x.source_opening_id is null
            )
            select i.code as item_code, i.name as item_name, i.unit, sum(x.quantity) as quantity, string_agg(distinct x.voucher_no, ', ') as voucher_nos
            from (select distinct * from x) x join items i on i.id = x.item_id
            group by i.code, i.name, i.unit order by i.code
            """, new { lids = nodes.Select(n => n.LineId).OfType<long>().ToArray() }, tx)).ToList();

        var root = info[roots[0].Key];
        return new
        {
            direction = forward ? "forward" : "backward", item_id = root.ItemId, item_code = root.ItemCode, item_name = root.ItemName, lot = lotLabel,
            truncated = r.Truncated, lots, nodes = nodeOut, uses, links, customers, suppliers, unlinked,
            summary = new
            {
                lots = lots.Count, derived = lots.Count(l => l.relation == "derived"), customers = customers.Select(c => c.partner_id).Distinct().Count(),
                sold = customers.Sum(c => c.quantity), returned = customers.Sum(c => c.returned), stock = lots.Sum(l => l.stock),
            },
        };
    }

    // ================================================================ hồ sơ thu hồi

    private static async Task<RecallHead> LoadAsync(IDbConnection conn, IDbTransaction tx, int companyId, int id, bool forUpdate = true)
        => await conn.QuerySingleOrDefaultAsync<RecallHead>($"""
            select id as "Id", recall_no as "RecallNo", recall_date::timestamp as "RecallDate", item_id as "ItemId", lot_no as "LotNo", status as "Status",
                   block_lots as "BlockLots"
            from lot_recalls where id = @id and company_id = @companyId{(forUpdate ? " for update" : "")}
            """, new { id, companyId }, tx) ?? throw new ErpException("Không tìm thấy hồ sơ thu hồi.", 404);

    private static void EnsureOpen(RecallHead h)
    {
        if (h.Status != "open") throw new ErpException($"Hồ sơ {h.RecallNo} đã đóng — mở lại hồ sơ trước khi sửa.", 409);
    }

    /// <summary>
    /// Chụp kết quả truy xuôi vào hồ sơ: thêm lô (mặt hàng × số lô; lô không số lô theo dòng nhập / dòng tồn đầu kỳ) và lần bán / giao hàng chưa có. Lô,
    /// khách đã có (kể cả lô người dùng bỏ chọn) giữ nguyên. Trả về số lô, số khách thêm.
    /// </summary>
    private static async Task<(int Lots, int Customers)> SnapshotAsync(IDbConnection conn, IDbTransaction tx, int companyId, RecallHead h)
    {
        var roots = await LotStore.FindAsync(conn, tx, companyId, h.ItemId, h.LotNo);
        if (roots.Count == 0) throw new ErpException($"Không tìm thấy lô \"{h.LotNo}\" (chỉ xét chứng từ nhập đã ghi sổ, tồn đầu kỳ).", 404);
        var r = await LotTrace.ForwardAsync(new DbLotGraph(conn, tx, companyId), roots);
        if (r.Truncated)
            throw new ErpException($"Lô liên quan quá nhiều (quá {LotTrace.MaxDepth} bậc hoặc {LotTrace.MaxNodes} lô) — kiểm tra dữ liệu chứng từ trước khi lập hồ sơ.");
        var info = await LotStore.InfoAsync(conn, tx, companyId, r.Nodes.Values.Select(n => n.Node));
        var existing = (await conn.QueryAsync<(int ItemId, string? LotNo, long? VoucherId, int? LineNo, int? OpeningId)>(
            "select item_id, lot_no, voucher_id, line_no, opening_id from lot_recall_lots where recall_id = @Id", new { h.Id }, tx)).ToList();
        string Key(int item, string? lotNo, long? vid, int? line, int? oid) => lotNo is not null ? $"{item}|N|{lotNo}" : oid is int o ? $"O{o}" : $"V{vid}|{line}";
        var have = existing.Select(e => Key(e.ItemId, e.LotNo, e.VoucherId, e.LineNo, e.OpeningId)).ToHashSet();
        var addLots = 0;
        foreach (var n in r.Nodes.Values.OrderBy(n => n.Depth))
        {
            if (!info.TryGetValue(n.Node.Key, out var i)) continue;
            long? vid = i.LotNo is null && i.LineId is not null ? i.VoucherId : null;
            int? line = vid is null ? null : i.LineNo;
            int? oid = i.LotNo is null ? i.OpeningId : null;
            if (!have.Add(Key(i.ItemId, i.LotNo, vid, line, oid))) continue;
            await conn.ExecuteAsync("""
                insert into lot_recall_lots(recall_id, item_id, lot_no, voucher_id, line_no, opening_id, relation, depth)
                values (@Id, @ItemId, @LotNo, @vid, @line, @oid, @relation, @depth)
                """, new { h.Id, i.ItemId, i.LotNo, vid, line, oid, relation = n.Relation, depth = n.Depth }, tx);
            addLots++;
        }
        var haveSales = (await conn.QueryAsync<(long, int)>(
            "select voucher_id, line_no from lot_recall_customers where recall_id = @Id and voucher_id is not null", new { h.Id }, tx)).ToHashSet();
        var addCustomers = 0;
        foreach (var (sale, _) in LotTrace.Customers(r))
        {
            if (!haveSales.Add((sale.VoucherId, sale.LineNo))) continue;
            var i = info.GetValueOrDefault(sale.From.Key);
            await conn.ExecuteAsync("""
                insert into lot_recall_customers(recall_id, partner_id, voucher_id, line_no, item_id, lot_no, sale_date, quantity)
                values (@Id, @PartnerId, @VoucherId, @LineNo, @itemId, @lot, @Date::date, @Quantity)
                """, new { h.Id, sale.PartnerId, sale.VoucherId, sale.LineNo, itemId = i?.ItemId ?? h.ItemId, lot = i?.Label, sale.Date, sale.Quantity }, tx);
            addCustomers++;
        }
        return (addLots, addCustomers);
    }

    private static async Task<Dictionary<int, decimal>> StockLeftAsync(IDbConnection conn, IDbTransaction? tx, int companyId, int[] ids, bool includedOnly = true)
        => (await conn.QueryAsync<(int Id, decimal Q)>($"""
            with x as ({RecallLotLines}), y as (select distinct x.recall_id, x.lid, x.oid from x join lot_recall_lots rl on rl.id = x.rl_id
                                                 where not @includedOnly or rl.included)
            select y.recall_id, coalesce(sum(m.quantity), 0) from y
            join lot_moves m on m.company_id = @companyId and (m.lot_line_id = y.lid or m.lot_opening_id = y.oid)
            group by y.recall_id
            """, new { companyId, ids, includedOnly }, tx)).ToDictionary(x => x.Id, x => x.Q);

    private static void MapRecalls(RouteGroupBuilder g)
    {
        g.MapGet("/recalls", async (HttpContext ctx, Db db, string? status) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var rows = (await conn.QueryAsync<RecallListRow>("""
                select r.id as "Id", r.recall_no as "RecallNo", r.recall_date::timestamp as "RecallDate", r.item_id as "ItemId", i.code as "ItemCode",
                       i.name as "ItemName", r.lot_no as "LotNo", r.reason as "Reason", r.block_lots as "BlockLots", r.status as "Status",
                       r.closed_date::timestamp as "ClosedDate",
                       (select count(*) from lot_recall_lots l where l.recall_id = r.id and l.included)::int as "Lots",
                       (select count(*) from lot_recall_customers c where c.recall_id = r.id)::int as "Customers",
                       (select count(*) from lot_recall_customers c where c.recall_id = r.id and c.status = 'pending')::int as "Pending",
                       (select count(*) from lot_recall_customers c where c.recall_id = r.id and c.status = 'notified')::int as "Notified",
                       (select count(*) from lot_recall_customers c where c.recall_id = r.id and c.status = 'returned')::int as "Returned",
                       (select count(*) from lot_recall_customers c where c.recall_id = r.id and c.status = 'closed')::int as "Unrecoverable",
                       coalesce((select sum(c.quantity) from lot_recall_customers c where c.recall_id = r.id), 0) as "Sold"
                from lot_recalls r join items i on i.id = r.item_id
                where r.company_id = @companyId and (@status::text is null or @status = 'all' or r.status = @status)
                order by r.recall_date desc, r.id desc
                """, new { companyId, status })).ToList();
            var ids = rows.Select(r => r.Id).ToArray();
            var stock = await StockLeftAsync(conn, null, companyId, ids);
            var back = (await conn.QueryAsync<(int Rid, decimal Q)>($"""
                with x as ({CustomerReturns}) select c.recall_id, sum(x.returned) from x join lot_recall_customers c on c.id = x.cid group by c.recall_id
                """, new { ids })).ToDictionary(x => x.Rid, x => x.Q);
            return Results.Ok(rows.Select(r => new
            {
                id = r.Id, recall_no = r.RecallNo, recall_date = r.RecallDate, item_id = r.ItemId, item_code = r.ItemCode, item_name = r.ItemName, lot_no = r.LotNo,
                reason = r.Reason, block_lots = r.BlockLots, status = r.Status, closed_date = r.ClosedDate, lots = r.Lots, customers = r.Customers,
                pending = r.Pending, notified = r.Notified, returned = r.Returned, unrecoverable = r.Unrecoverable, sold = r.Sold,
                returned_qty = back.GetValueOrDefault(r.Id), stock_left = stock.GetValueOrDefault(r.Id),
                progress = r.Customers == 0 ? 100m : decimal.Round(100m * (r.Returned + r.Unrecoverable) / r.Customers, 1),
            }));
        }).RequirePerm(Perm.VoucherView);

        g.MapGet("/recalls/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var head = await conn.QuerySingleOrDefaultAsync("""
                select r.id, r.recall_no, r.recall_date, r.item_id, i.code as item_code, i.name as item_name, i.unit, r.lot_no, r.reason, r.description,
                       r.block_lots, r.status, r.closed_date, r.close_note, cu.full_name as closed_by_name, u.full_name as created_by_name, r.created_at
                from lot_recalls r join items i on i.id = r.item_id left join users u on u.id = r.created_by left join users cu on cu.id = r.closed_by
                where r.id = @id and r.company_id = @companyId
                """, new { id, companyId }) ?? throw new ErpException("Không tìm thấy hồ sơ thu hồi.", 404);
            var ids = new[] { id };
            var lots = await conn.QueryAsync($"""
                with x as ({RecallLotLines}),
                s as (select x.rl_id, coalesce(sum(m.quantity), 0) as stock
                      from x join lot_moves m on m.company_id = @companyId and (m.lot_line_id = x.lid or m.lot_opening_id = x.oid) group by x.rl_id),
                d as (select x.rl_id, sum(coalesce(t.quantity, o.quantity)) as received, min(coalesce(v.posting_date, o.lot_date, c.start_date))::timestamp as first_date,
                             min(coalesce(t.expiry_date, o.expiry_date))::timestamp as expiry_date,
                             string_agg(distinct coalesce(v.voucher_type || ' ' || v.voucher_no, 'Tồn đầu kỳ'), ', ') as receipts
                      from x left join trade_lines t on t.id = x.lid left join vouchers v on v.id = t.voucher_id
                      left join item_openings o on o.id = x.oid left join companies c on c.id = o.company_id group by x.rl_id)
                select rl.id, rl.item_id, i.code as item_code, i.name as item_name, i.unit, coalesce(rl.lot_no, lv.voucher_no, 'Tồn đầu kỳ') as lot, rl.lot_no,
                       rl.relation, rl.depth, rl.included, coalesce(d.received, 0) as received, d.first_date, d.expiry_date, d.receipts,
                       coalesce(s.stock, 0) as stock
                from lot_recall_lots rl join items i on i.id = rl.item_id left join vouchers lv on lv.id = rl.voucher_id
                left join s on s.rl_id = rl.id left join d on d.rl_id = rl.id
                where rl.recall_id = @id order by rl.depth, i.code, rl.id
                """, new { id, ids, companyId });
            var customers = await conn.QueryAsync($"""
                with x as ({CustomerReturns})
                select c.id, c.partner_id, p.code as partner_code, p.name as partner_name, p.phone as partner_phone, c.voucher_id, v.voucher_type, v.voucher_no,
                       c.line_no, c.item_id, i.code as item_code, i.name as item_name, c.lot_no, c.sale_date, c.quantity, c.status, c.notified_date, c.contact,
                       c.note, coalesce(x.returned, 0) as returned, x.return_nos, u.full_name as updated_by_name, c.updated_at
                from lot_recall_customers c join items i on i.id = c.item_id left join partners p on p.id = c.partner_id
                left join vouchers v on v.id = c.voucher_id left join users u on u.id = c.updated_by left join x on x.cid = c.id
                where c.recall_id = @id order by p.code nulls last, c.sale_date, c.id
                """, new { id, ids });
            return Results.Ok(new { recall = head, lots, customers });
        }).RequirePerm(Perm.VoucherView);

        g.MapPost("/recalls", async (HttpContext ctx, Db db, RecallInput i) =>
        {
            var companyId = ctx.CompanyId();
            var lot = Clean(i.Lot, 60) ?? throw new ErpException("Chọn lô cần thu hồi.");
            var reason = Clean(i.Reason, 500) ?? throw new ErpException("Ghi lý do thu hồi.");
            if (i.RecallDate == default) throw new ErpException("Nhập ngày lập hồ sơ thu hồi.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await conn.ExecuteAsync("select pg_advisory_xact_lock(hashtext('lot-recall:' || @companyId))", new { companyId }, tx);
            if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from items where id = @ItemId and company_id = @companyId)", new { i.ItemId, companyId }, tx))
                throw new ErpException("Mặt hàng không thuộc đơn vị đang làm việc.");
            var dup = await conn.ExecuteScalarAsync<string?>("""
                select recall_no from lot_recalls where company_id = @companyId and item_id = @ItemId and lot_no = @lot and status = 'open' limit 1
                """, new { companyId, i.ItemId, lot }, tx);
            if (dup is not null) throw new ErpException($"Lô này đang có hồ sơ thu hồi {dup} mở — cập nhật hồ sơ đó (Cập nhật theo truy xuất).", 409);
            var d = i.RecallDate.Date;
            var seq = await conn.ExecuteScalarAsync<int>("""
                select coalesce(max(substring(recall_no from 8)::int), 0) + 1 from lot_recalls
                where company_id = @companyId and recall_no like @prefix and substring(recall_no from 8) ~ '^[0-9]+$'
                """, new { companyId, prefix = RecallRules.Number(d, 0)[..7] + "%" }, tx);
            var no = RecallRules.Number(d, seq);
            var rid = await conn.ExecuteScalarAsync<int>("""
                insert into lot_recalls(company_id, recall_no, recall_date, item_id, lot_no, reason, description, block_lots, created_by)
                values (@companyId, @no, @d::date, @ItemId, @lot, @reason, @desc, @BlockLots, @userId) returning id
                """, new { companyId, no, d, i.ItemId, lot, reason, desc = Clean(i.Description, 4000), i.BlockLots, userId = ctx.UserId() }, tx);
            var head = await LoadAsync(conn, tx, companyId, rid);
            var (lots, customers) = await SnapshotAsync(conn, tx, companyId, head);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "create", "lot_recall", rid,
                $"{no}: lô {lot}, {lots} lô liên quan, {customers} lần bán{(i.BlockLots ? ", chặn lô" : "")}");
            await tx.CommitAsync();
            return Results.Ok(new { id = rid, recall_no = no, lots, customers });
        }).RequirePerm(Perm.RecallEdit);

        g.MapPut("/recalls/{id:int}", async (HttpContext ctx, Db db, int id, RecallUpdateInput i) =>
        {
            var companyId = ctx.CompanyId();
            var reason = Clean(i.Reason, 500) ?? throw new ErpException("Ghi lý do thu hồi.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var h = await LoadAsync(conn, tx, companyId, id);
            EnsureOpen(h);
            await conn.ExecuteAsync("""
                update lot_recalls set reason = @reason, description = @desc, block_lots = @BlockLots, updated_by = @userId, updated_at = now() where id = @id
                """, new { id, reason, desc = Clean(i.Description, 4000), i.BlockLots, userId = ctx.UserId() }, tx);
            if (h.BlockLots != i.BlockLots)
                await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "update", "lot_recall", id, $"{h.RecallNo}: {(i.BlockLots ? "chặn lô" : "bỏ chặn lô")}");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.RecallEdit);

        g.MapPost("/recalls/{id:int}/refresh", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var h = await LoadAsync(conn, tx, companyId, id);
            EnsureOpen(h);
            var (lots, customers) = await SnapshotAsync(conn, tx, companyId, h);
            if (lots + customers > 0)
                await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "refresh", "lot_recall", id, $"{h.RecallNo}: thêm {lots} lô, {customers} lần bán");
            await tx.CommitAsync();
            return Results.Ok(new { lots, customers });
        }).RequirePerm(Perm.RecallEdit);

        g.MapPut("/recalls/{id:int}/lots/{lid:long}", async (HttpContext ctx, Db db, int id, long lid, RecallLotInput i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var h = await LoadAsync(conn, tx, companyId, id);
            EnsureOpen(h);
            var rel = await conn.ExecuteScalarAsync<string?>("select relation from lot_recall_lots where id = @lid and recall_id = @id", new { lid, id }, tx)
                      ?? throw new ErpException("Không tìm thấy lô của hồ sơ.", 404);
            if (rel == "root" && !i.Included) throw new ErpException("Lô gốc của hồ sơ luôn thuộc phạm vi thu hồi.");
            await conn.ExecuteAsync("update lot_recall_lots set included = @Included where id = @lid", new { lid, i.Included }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "update", "lot_recall", id, $"{h.RecallNo}: {(i.Included ? "thêm" : "bỏ")} lô #{lid}");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.RecallEdit);

        g.MapPut("/recalls/{id:int}/customers/{cid:long}", async (HttpContext ctx, Db db, int id, long cid, RecallCustomerInput i) =>
        {
            var companyId = ctx.CompanyId();
            var status = i.Status ?? "pending";
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var h = await LoadAsync(conn, tx, companyId, id);
            EnsureOpen(h);
            var note = Clean(i.Note, 500);
            RecallRules.ValidateCustomer(status, i.NotifiedDate, note, h.RecallDate);
            var n = await conn.ExecuteAsync("""
                update lot_recall_customers set status = @status, notified_date = @nd::date, contact = @contact, note = @note, updated_by = @userId, updated_at = now()
                where id = @cid and recall_id = @id
                """, new { cid, id, status, nd = i.NotifiedDate?.Date, contact = Clean(i.Contact, 200), note, userId = ctx.UserId() }, tx);
            if (n == 0) throw new ErpException("Không tìm thấy khách hàng của hồ sơ.", 404);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "update", "lot_recall", id, $"{h.RecallNo}: khách #{cid} → {RecallRules.StatusName(status)}");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.RecallEdit);

        g.MapPost("/recalls/{id:int}/close", async (HttpContext ctx, Db db, int id, RecallCloseInput i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var h = await LoadAsync(conn, tx, companyId, id);
            EnsureOpen(h);
            if (i.ClosedDate == default || i.ClosedDate.Date < h.RecallDate.Date) throw new ErpException("Ngày đóng hồ sơ không trước ngày lập hồ sơ.");
            var open = await conn.ExecuteScalarAsync<int>(
                "select count(*)::int from lot_recall_customers where recall_id = @id and status in ('pending', 'notified')", new { id }, tx);
            var stock = (await StockLeftAsync(conn, tx, companyId, [id])).GetValueOrDefault(id);
            var note = Clean(i.Note, 500);
            RecallRules.ValidateClose(open, stock, i.Release, note);
            await conn.ExecuteAsync("""
                update lot_recalls set status = 'closed', closed_date = @d::date, close_note = @note, closed_by = @userId, updated_by = @userId, updated_at = now()
                where id = @id
                """, new { id, d = i.ClosedDate.Date, note, userId = ctx.UserId() }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "close", "lot_recall", id,
                $"{h.RecallNo}: {note}{(stock > 0 ? $" — giải phóng lô còn tồn {stock:#,0.###}" : "")}");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.RecallApprove);

        g.MapPost("/recalls/{id:int}/reopen", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var h = await LoadAsync(conn, tx, companyId, id);
            if (h.Status != "closed") throw new ErpException("Hồ sơ đang mở.");
            var dup = await conn.ExecuteScalarAsync<string?>("""
                select recall_no from lot_recalls where company_id = @companyId and item_id = @ItemId and lot_no = @LotNo and status = 'open' and id <> @Id limit 1
                """, new { companyId, h.ItemId, h.LotNo, h.Id }, tx);
            if (dup is not null) throw new ErpException($"Lô này đang có hồ sơ thu hồi {dup} mở — không mở lại được.", 409);
            await conn.ExecuteAsync("""
                update lot_recalls set status = 'open', closed_date = null, close_note = null, closed_by = null, updated_by = @userId, updated_at = now() where id = @id
                """, new { id, userId = ctx.UserId() }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "reopen", "lot_recall", id, h.RecallNo);
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.RecallApprove);

        g.MapDelete("/recalls/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var h = await LoadAsync(conn, tx, companyId, id);
            EnsureOpen(h);
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from lot_recall_customers where recall_id = @id and status <> 'pending')", new { id }, tx))
                throw new ErpException("Hồ sơ đã ghi nhận liên hệ / thu hồi khách hàng — không xoá được, hãy đóng hồ sơ.", 409);
            await conn.ExecuteAsync("delete from lot_recalls where id = @id", new { id }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "delete", "lot_recall", id, h.RecallNo);
            await tx.CommitAsync();
            return Results.NoContent();
        }).RequirePerm(Perm.RecallApprove);
    }

    private sealed record RecallListRow(int Id, string RecallNo, DateTime RecallDate, int ItemId, string ItemCode, string ItemName, string LotNo, string Reason,
        bool BlockLots, string Status, DateTime? ClosedDate, int Lots, int Customers, int Pending, int Notified, int Returned, int Unrecoverable, decimal Sold);
}
