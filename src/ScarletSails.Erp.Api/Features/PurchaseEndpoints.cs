using Dapper;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record ReorderItem(int ItemId, int? SupplierId, decimal Quantity, decimal? UnitPrice);
/// <param name="WarehouseId">Kho nhận cho mọi dòng của các đơn lập ra.</param>
public sealed record ReorderInput(DateTime OrderDate, DateTime? DeliveryDate, string? Description, List<ReorderItem> Items, int? WarehouseId = null);

/// <summary>
/// Mua hàng: gợi ý đặt hàng theo tồn kho (tồn + đang đặt mua − đã nhận đặt bán so với tồn tối thiểu / tối đa) → lập đơn mua hàng loạt
/// theo nhà cung cấp; phân tích giá mua theo mặt hàng × nhà cung cấp.
/// </summary>
public static class PurchaseEndpoints
{
    private sealed record ItemRef(int Id, string Code, decimal? VatRate, string ItemType);
    private sealed record SupplierRef(int Id, string Code, string Name);

    /// <summary>Một mặt hàng dưới tồn tối thiểu.</summary>
    /// <param name="Pending">Đang nằm ở đơn mua nháp, đề nghị mua: chưa tính là sắp về.</param>
    /// <param name="Make">Tự sản xuất (khai, hoặc có định mức).</param>
    /// <param name="Issued">Lượng xuất 90 ngày gần đây, không kể chuyển kho. <paramref name="History"/>: số ngày có số liệu tồn.</param>
    internal sealed record ReorderRow(int ItemId, string ItemCode, string ItemName, string? Unit, decimal OnHand, decimal OnOrder, decimal Reserved, decimal Available, decimal Pending, decimal MinStock, decimal MaxStock,
        decimal MinOrderQty, decimal OrderMultiple, int LeadDays, bool Make, int? SupplierId, string? SupplierName, decimal? UnitPrice, decimal Issued, int History);

    /// <summary>Mặt hàng có lượng khả dụng dưới tồn tối thiểu (màn Gợi ý đặt hàng và agent Tồn kho dùng chung).</summary>
    internal const string ReorderSql = """
        with stock as (
            select item_id, sum(q) as q from (
                select item_id, quantity as q from item_openings where company_id = @companyId
                union all
                select item_id, qty_in - qty_out from stock_entries where company_id = @companyId and posting_date <= current_date
            ) x group by item_id
        ), rest as (
            select o.kind, ol.item_id,
                   -- Phần còn phải giao / nhận theo hàng thực xuất / nhập (như tồn kho, MRP): chứng từ đã ghi sổ, bỏ dòng hoá đơn lập từ phiếu giao (tránh trừ hai lần).
                   sum(greatest(ol.quantity - coalesce((select sum(trade_order_qty(v.voucher_type, t.quantity)) from trade_lines t join vouchers v on v.id = t.voucher_id
                                                        where t.order_line_id = ol.id and t.delivery_line_id is null and v.status = 'posted'), 0), 0)) as q
            from orders o join order_lines ol on ol.order_id = o.id
            where o.company_id = @companyId and o.status = 'open' and o.kind in ('SO', 'PO')
            group by o.kind, ol.item_id
        ), pending as (
            -- Đơn mua nháp và đề nghị mua đang mở chưa đặt: chưa tính là sắp về, chỉ để không đặt trùng.
            select item_id, sum(q) as q from (
                select ol.item_id, ol.quantity as q from orders o join order_lines ol on ol.order_id = o.id where o.company_id = @companyId and o.kind = 'PO' and o.status = 'draft'
                union all
                select ol.item_id, greatest(ol.quantity - coalesce((select sum(x.quantity) from order_lines x join orders xo on xo.id = x.order_id
                                                                    where x.request_line_id = ol.id and xo.kind = 'PO' and xo.status <> 'cancelled'), 0), 0)
                from orders o join order_lines ol on ol.order_id = o.id where o.company_id = @companyId and o.kind = 'PR' and o.status = 'open'
            ) x group by item_id
        ), used as (
            select item_id, coalesce(sum(qty_out) filter (where voucher_type <> 'CK' and posting_date > current_date - 90), 0) as issued, min(posting_date) as first
            from stock_entries where company_id = @companyId and posting_date <= current_date group by item_id
        ), buys as (
            -- Lần mua gần nhất (theo ngày hạch toán) của từng mặt hàng với từng nhà cung cấp.
            select distinct on (t.item_id, v.partner_id) t.item_id, v.partner_id, round(t.net_vnd / nullif(t.quantity, 0), 2) as price, v.posting_date
            from trade_lines t join vouchers v on v.id = t.voucher_id
            where v.company_id = @companyId and v.voucher_type = 'MH' and v.status = 'posted' and t.quantity > 0 and v.partner_id is not null
            order by t.item_id, v.partner_id, v.posting_date desc, v.id desc
        ), last_buy as (
            select distinct on (item_id) item_id, partner_id, price from buys order by item_id, posting_date desc
        ), prices as (
            select item_id, jsonb_object_agg(partner_id::text, jsonb_build_object('price', price, 'date', posting_date)) as supplier_prices from buys group by item_id
        ), base as (
            select i.id as item_id, i.code as item_code, i.name as item_name, i.unit, g.name as group_name, i.group_id,
                   i.min_order_qty, i.order_multiple, i.lead_time_days, coalesce(pe.q, 0) as pending, coalesce(u.issued, 0) as issued,
                   coalesce(current_date - case when exists(select 1 from item_openings o where o.item_id = i.id) then (select least(c.start_date, u.first) from companies c where c.id = i.company_id) else u.first end, 0) as history,
                   i.supply_type = 'make' or (i.supply_type = 'auto' and i.id in (select n.product_id from bom_norms n where n.company_id = @companyId and n.kind = 'production' and (n.valid_to is null or n.valid_to >= current_date))) as make,
                   item_min_stock(i.id, null) as min_stock, item_max_stock(i.id) as max_stock, coalesce(s.q, 0) as on_hand, coalesce(po.q, 0) as on_order, coalesce(so.q, 0) as reserved,
                   coalesce(i.supplier_id, lb.partner_id) as supplier_id, i.purchase_price, pr.supplier_prices, lb.price as any_price
            from items i
            left join item_groups g on g.id = i.group_id
            left join stock s on s.item_id = i.id
            left join rest po on po.item_id = i.id and po.kind = 'PO'
            left join rest so on so.item_id = i.id and so.kind = 'SO'
            left join pending pe on pe.item_id = i.id
            left join used u on u.item_id = i.id
            left join last_buy lb on lb.item_id = i.id
            left join prices pr on pr.item_id = i.id
            where i.company_id = @companyId and i.is_active and i.item_type <> 'service' and item_min_stock(i.id, null) > 0
        )
        select b.*, (b.supplier_prices -> b.supplier_id::text ->> 'price')::numeric as last_price,
               (b.supplier_prices -> b.supplier_id::text ->> 'date')::date as last_date, b.on_hand + b.on_order - b.reserved as available,
               -- Theo SL đặt tối thiểu, bội số đặt của mặt hàng (như MRP).
               ceil(greatest(case when b.max_stock > b.min_stock then b.max_stock else b.min_stock end - (b.on_hand + b.on_order - b.reserved), b.min_order_qty) / coalesce(nullif(b.order_multiple, 0), 0.001))
                   * coalesce(nullif(b.order_multiple, 0), 0.001) as suggest_qty,
               p.code as supplier_code, p.name as supplier_name,
               -- Giá gợi ý: lần mua gần nhất từ NCC đã chọn → giá mua trong danh mục → lần mua gần nhất từ NCC bất kỳ.
               coalesce((b.supplier_prices -> b.supplier_id::text ->> 'price')::numeric, nullif(b.purchase_price, 0), b.any_price) as unit_price
        from base b left join partners p on p.id = b.supplier_id
        where b.on_hand + b.on_order - b.reserved < b.min_stock
          and (@groupId::int is null or b.group_id = @groupId) and (@supplierId::int is null or b.supplier_id = @supplierId)
        order by p.code nulls last, b.item_code
        """;

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/purchase").RequireAuthorization().CompanyScope();

        g.MapGet("/reorder", async (HttpContext ctx, Db db, int? groupId, int? supplierId) =>
        {
            await using var conn = await db.OpenAsync();
            var rows = await conn.QueryAsync(ReorderSql, new { companyId = ctx.CompanyId(), groupId, supplierId });
            return Results.Ok(rows);
        }).RequirePerm(Perm.VoucherView);

        g.MapPost("/reorder/orders", async (HttpContext ctx, Db db, ReorderInput i) =>
        {
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var made = await CreateOrdersAsync(conn, tx, ctx.CompanyId(), ctx.UserId(), i);
            await tx.CommitAsync();
            return Results.Ok(made.Select(m => new { order_id = m.Id, order_no = m.No, supplier_code = m.SupplierCode, supplier_name = m.SupplierName, lines = m.Lines, total = m.Total }));
        }).RequirePerm(Perm.VoucherEdit);

        // Phân tích giá mua: mỗi mặt hàng × nhà cung cấp — số lần mua, lượng, giá bình quân / thấp / cao / gần nhất (VND sau chiết khấu, trước thuế).
        api.MapGroup("/reports").RequireAuthorization().CompanyScope().MapGet("/purchase-prices",
            async (HttpContext ctx, Db db, DateTime? from, DateTime? to, int? groupId, int? itemId) =>
            {
                var toDate = (to ?? DateTime.Today).Date;
                var fromDate = (from ?? new DateTime(toDate.Year, 1, 1)).Date;
                if (fromDate > toDate) throw new ErpException("Từ ngày phải nhỏ hơn hoặc bằng đến ngày.");
                await using var conn = await db.OpenAsync();
                return Results.Ok(await conn.QueryAsync("""
                    with l as (
                        select t.item_id, v.partner_id, v.voucher_date, v.id as voucher_id, t.quantity, t.net_vnd,
                               t.net_vnd / nullif(t.quantity, 0) as price
                        from trade_lines t join vouchers v on v.id = t.voucher_id
                        where v.company_id = @companyId and v.voucher_type = 'MH' and v.status = 'posted' and t.quantity > 0
                          and v.voucher_date between @fromDate::date and @toDate::date
                          and (@itemId::int is null or t.item_id = @itemId)
                    ), agg as (
                        select item_id, partner_id, count(distinct voucher_id) as purchases, sum(quantity) as quantity, sum(net_vnd) as value,
                               round(sum(net_vnd) / nullif(sum(quantity), 0), 2) as avg_price, round(min(price), 2) as min_price,
                               round(max(price), 2) as max_price, max(voucher_date) as last_date
                        from l group by item_id, partner_id
                    )
                    select a.*, i.code as item_code, i.name as item_name, i.unit, g.name as group_name, p.code as supplier_code, p.name as supplier_name,
                           (select round(x.price, 2) from l x where x.item_id = a.item_id and x.partner_id is not distinct from a.partner_id
                            order by x.voucher_date desc, x.voucher_id desc limit 1) as last_price,
                           min(a.avg_price) over (partition by a.item_id) as best_avg,
                           count(*) over (partition by a.item_id) as suppliers
                    from agg a join items i on i.id = a.item_id left join item_groups g on g.id = i.group_id left join partners p on p.id = a.partner_id
                    where (@groupId::int is null or i.group_id = @groupId)
                    order by i.code, a.avg_price
                    """, new { companyId = ctx.CompanyId(), fromDate, toDate, groupId, itemId }));
            }).RequirePerm(Perm.ReportView);
    }

    internal sealed record MadeOrder(int Id, string No, string SupplierCode, string SupplierName, int Lines, decimal Total);

    /// <summary>Lập đơn mua từ danh sách mặt hàng: mỗi nhà cung cấp một đơn, thuế suất theo mặt hàng.</summary>
    internal static async Task<List<MadeOrder>> CreateOrdersAsync(Npgsql.NpgsqlConnection conn, Npgsql.NpgsqlTransaction tx, int companyId, int userId, ReorderInput i, string status = "open")
    {
        var items = (i.Items ?? []).Where(x => x.Quantity > 0).ToList();
        if (items.Count == 0) throw new ErpException("Chưa chọn mặt hàng nào.");
        if (items.Select(x => x.ItemId).Distinct().Count() != items.Count) throw new ErpException("Mỗi mặt hàng chỉ một dòng.");
        if (i.DeliveryDate is DateTime dd && dd.Date < i.OrderDate.Date) throw new ErpException("Ngày giao không được trước ngày đặt.");
        var refs = (await conn.QueryAsync<ItemRef>(
            "select id as \"Id\", code as \"Code\", vat_rate as \"VatRate\", item_type as \"ItemType\" from items where company_id = @companyId and id = any(@ids)",
            new { companyId, ids = items.Select(x => x.ItemId).ToArray() }, tx)).ToDictionary(x => x.Id);
        if (refs.Count != items.Count) throw new ErpException("Có mặt hàng không thuộc đơn vị đang làm việc.");
        var missing = items.Where(x => x.SupplierId is null).Select(x => refs[x.ItemId].Code).ToList();
        if (missing.Count > 0) throw new ErpException($"Chưa chọn nhà cung cấp cho: {string.Join(", ", missing)}.");
        var suppliers = (await conn.QueryAsync<SupplierRef>(
            "select id as \"Id\", code as \"Code\", name as \"Name\" from partners where company_id = @companyId and id = any(@ids) and is_supplier",
            new { companyId, ids = items.Select(x => x.SupplierId!.Value).Distinct().ToArray() }, tx)).ToDictionary(x => x.Id);
        var result = new List<MadeOrder>();
        foreach (var grp in items.GroupBy(x => x.SupplierId!.Value).OrderBy(x => suppliers.GetValueOrDefault(x.Key)?.Code))
        {
            var sup = suppliers.GetValueOrDefault(grp.Key) ?? throw new ErpException("Có nhà cung cấp không hợp lệ.");
            var lines = grp.Select(x => new OrderLineInput(x.ItemId, null, x.Quantity, x.UnitPrice ?? 0, null, null, refs[x.ItemId].VatRate, WarehouseId: i.WarehouseId)).ToList();
            var desc = string.IsNullOrWhiteSpace(i.Description) ? "Đặt hàng bổ sung tồn kho" : i.Description.Trim();
            var oid = await TradeEndpoints.SaveOrderInTx(conn, tx, companyId, userId, null,
                new OrderInput("PO", null, i.OrderDate.Date, i.DeliveryDate?.Date, sup.Id, desc, status, lines));
            var o = await conn.QuerySingleAsync<(string No, decimal Total)>("select order_no, total_amount from orders where id = @oid", new { oid }, tx);
            result.Add(new(oid, o.No, sup.Code, sup.Name, lines.Count, o.Total));
        }
        return result;
    }
}
