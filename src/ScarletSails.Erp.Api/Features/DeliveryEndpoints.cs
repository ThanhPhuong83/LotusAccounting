using Dapper;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Phiếu giao hàng (141): dòng phiếu giao đã ghi sổ còn chưa lập hoá đơn — để lập hoá đơn từ phiếu giao và báo cáo hàng đã giao chưa xuất hoá đơn
/// (số ngày đã giao, giá trị theo giá vốn đang nằm trên TK 157, giá bán theo đơn hàng).
/// </summary>
public static class DeliveryEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/deliveries").RequireAuthorization().CompanyScope();

        g.MapGet("/pending", async (HttpContext ctx, Db db, int? partnerId, long? voucherId, DateTime? asOf) =>
        {
            var d = (asOf ?? DateTime.Today).Date;
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select t.id as delivery_line_id, v.id as voucher_id, v.voucher_no, v.voucher_date, v.partner_id, coalesce(v.partner_name, p.name) as partner_name,
                       o.order_no, t.order_line_id, t.item_id, i.code as item_code, i.name as item_name, i.unit, t.warehouse_id, t.description,
                       t.quantity, coalesce(b.billed, 0) as billed_qty, dms_delivery_accepted(t.id, t.quantity) - coalesce(b.billed, 0) as remaining_qty,
                       t.uom, t.uom_factor, t.cost_amount, t.cost_amount - coalesce(b.billed_cost, 0) - coalesce(bk.cost, 0) as remaining_cost,
                       (select dd.status from dms_deliveries dd where dd.voucher_id = v.id) as pod_status,
                       ol.unit_price as order_unit_price, ol.uom_price as order_uom_price, ol.uom as order_uom, ol.discount_rate as order_discount_rate,
                       ol.vat_rate as order_vat_rate, (@d::date - v.voucher_date) as days, v.currency
                from trade_lines t
                join vouchers v on v.id = t.voucher_id
                join items i on i.id = t.item_id
                left join partners p on p.id = v.partner_id
                left join orders o on o.id = v.order_id
                left join order_lines ol on ol.id = t.order_line_id
                left join lateral (
                    select sum(x.quantity) as billed, sum(x.cost_amount) filter (where xv.status = 'posted') as billed_cost
                    from trade_lines x join vouchers xv on xv.id = x.voucher_id
                    where x.delivery_line_id = t.id and (@voucherId::bigint is null or x.voucher_id <> @voucherId)
                ) b on true
                left join lateral (
                    select sum(x.cost_amount) as cost from trade_lines x join vouchers xv on xv.id = x.voucher_id
                    where x.source_line_id = t.id and xv.voucher_type = 'NK' and xv.is_delivery and xv.status = 'posted'
                ) bk on true
                where v.company_id = @companyId and v.is_delivery and v.voucher_type = 'XK' and v.status = 'posted' and v.voucher_date <= @d::date
                  and (@partnerId::int is null or v.partner_id = @partnerId)
                  and dms_delivery_accepted(t.id, t.quantity) - coalesce(b.billed, 0) > 0
                order by v.voucher_date, v.voucher_no, t.line_no
                """, new { companyId = ctx.CompanyId(), partnerId, voucherId, d }));
        }).RequirePerm(Perm.VoucherView);
    }
}
