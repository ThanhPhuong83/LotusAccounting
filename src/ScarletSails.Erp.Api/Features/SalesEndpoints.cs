using Dapper;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Bán hàng / mua hàng: tình hình thực hiện đơn hàng theo từng dòng (đặt — đã lập hoá đơn — còn lại, trễ hạn giao).
/// </summary>
public static class SalesEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        var r = api.MapGroup("/reports").RequireAuthorization().CompanyScope();

        r.MapGet("/order-progress", async (HttpContext ctx, Db db, string kind, DateTime? from, DateTime? to, string? status, int? partnerId, bool? onlyOpen) =>
        {
            var k = kind?.Trim().ToUpperInvariant();
            if (k is not ("SO" or "PO")) throw new ErpException("Loại đơn phải là SO (đơn bán) hoặc PO (đơn mua).");
            var toDate = (to ?? DateTime.Today).Date;
            var fromDate = (from ?? new DateTime(toDate.Year, 1, 1)).Date;
            if (fromDate > toDate) throw new ErpException("Từ ngày phải nhỏ hơn hoặc bằng đến ngày.");
            await using var conn = await db.OpenAsync();
            var rows = await conn.QueryAsync($"""
                select o.id as order_id, o.order_no, o.order_date, o.delivery_date, o.status, o.currency,
                       p.id as partner_id, p.code as partner_code, p.name as partner_name, sp.name as salesperson_name,
                       ol.line_no, i.code as item_code, i.name as item_name, i.unit, (select w.code from warehouses w where w.id = ol.warehouse_id) as warehouse_code,
                       ol.quantity, coalesce(inv.q, 0) as invoiced_qty, greatest(ol.quantity - coalesce(inv.q, 0), 0) as remaining_qty,
                       round((ol.amount - ol.discount_amount) * o.exchange_rate, 0) as ordered_value,
                       coalesce(inv.net, 0) as invoiced_value,
                       round((ol.amount - ol.discount_amount) * o.exchange_rate * greatest(ol.quantity - coalesce(inv.q, 0), 0) / nullif(ol.quantity, 0), 0) as remaining_value,
                       case when o.delivery_date < current_date and ol.quantity - coalesce(inv.q, 0) > 0 and o.status = 'open'
                            then current_date - o.delivery_date else 0 end as days_late,
                       inv.vouchers, coalesce(dr.q, 0) as draft_qty, dr.vouchers as draft_vouchers
                from orders o
                join partners p on p.id = o.partner_id
                left join partners sp on sp.id = o.salesperson_id
                join order_lines ol on ol.order_id = o.id
                join items i on i.id = ol.item_id
                left join lateral (
                    select sum(trade_order_qty(v.voucher_type, t.quantity)) as q, sum(trade_order_qty(v.voucher_type, t.net_vnd)) as net,
                           string_agg(distinct v.voucher_no, ', ') as vouchers
                    -- Không tính phiếu giao hàng: hoá đơn lập từ phiếu giao cũng mang dòng đơn — tính cả hai là trùng (như TradeEndpoints "invoiced").
                    -- Chỉ hoá đơn đã ghi sổ; hoá đơn nháp chưa tính là đã lập (hiện riêng ở dr).
                    from trade_lines t join vouchers v on v.id = t.voucher_id where t.order_line_id = ol.id and not v.is_delivery and v.status = 'posted'
                ) inv on true
                left join lateral (
                    select sum(trade_order_qty(v.voucher_type, t.quantity)) as q, string_agg(distinct v.voucher_no, ', ') as vouchers
                    from trade_lines t join vouchers v on v.id = t.voucher_id where t.order_line_id = ol.id and not v.is_delivery and v.status <> 'posted'
                ) dr on true
                where o.company_id = @companyId and o.kind = @k and o.order_date between @fromDate::date and @toDate::date
                  and (@status::text is null or o.status = @status) and (@partnerId::int is null or o.partner_id = @partnerId)
                  and (not @onlyOpen or ol.quantity - coalesce(inv.q, 0) > 0){DataScopeGuard.OrderFilter}
                order by o.order_date, o.order_no, ol.line_no
                limit 20000
                """, new { companyId = ctx.CompanyId(), k, fromDate, toDate, status = string.IsNullOrWhiteSpace(status) ? null : status.Trim(), partnerId,
                    onlyOpen = onlyOpen ?? false, scoped = ctx.Scoped(), scopeUser = ctx.UserId() });
            return RowLimit.Ok(ctx, rows, 20000);
        }).RequirePerm(Perm.ReportView).ScopeAware(); // người bị giới hạn: chỉ đơn trong phạm vi, như danh sách đơn hàng
    }
}
