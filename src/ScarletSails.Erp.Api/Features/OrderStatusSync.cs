using Dapper;
using System.Data;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Đơn mua / đơn bán tự "Hoàn thành" khi đủ (303, người dùng chọn 18/12/2026): mọi dòng đơn đã nhận / giao đủ và lập hoá đơn đủ theo chứng từ
/// đã ghi sổ (cùng cách tính cột Đã nhận / Đã giao, Đã lập HĐ của danh sách đơn). Chứng từ bỏ ghi / xoá / sửa làm thiếu thì đơn tự hoàn thành mở lại.
/// Đơn người dùng đổi trạng thái tay (auto_done = false) không bị đổi; đơn Nháp, Huỷ không xét.
/// </summary>
internal static class OrderStatusSync
{
    /// <summary>Đơn có dòng gắn với chứng từ hàng hoá — gọi trước khi sửa / xoá chứng từ (dòng cũ mất sau đó).</summary>
    internal static async Task<int[]> OrdersOfVoucherAsync(IDbConnection conn, IDbTransaction tx, long voucherId)
        => (await conn.QueryAsync<int>("""
            select distinct ol.order_id from trade_lines t join order_lines ol on ol.id = t.order_line_id where t.voucher_id = @voucherId
            """, new { voucherId }, tx)).ToArray();

    internal static async Task SyncVoucherAsync(IDbConnection conn, IDbTransaction tx, long voucherId)
        => await SyncAsync(conn, tx, await OrdersOfVoucherAsync(conn, tx, voucherId));

    internal static async Task SyncAsync(IDbConnection conn, IDbTransaction tx, IEnumerable<int> orderIds)
    {
        var ids = orderIds.Distinct().ToArray();
        if (ids.Length == 0) return;
        await conn.ExecuteAsync("""
            with q as (
                select o.id, bool_and(x.delivered >= ol.quantity and x.invoiced >= ol.quantity) as full
                from orders o join order_lines ol on ol.order_id = o.id
                cross join lateral (
                    select coalesce(sum(t.quantity) filter (where not v.is_delivery), 0) as invoiced,
                           coalesce(sum(t.quantity) filter (where t.delivery_line_id is null), 0) as delivered
                    from trade_lines t join vouchers v on v.id = t.voucher_id
                    where t.order_line_id = ol.id and v.status = 'posted') x
                where o.id = any(@ids) and o.kind in ('PO', 'SO') and o.status in ('open', 'done')
                group by o.id)
            update orders o set status = case when q.full then 'done' else 'open' end, auto_done = q.full, updated_at = now()
            from q
            where o.id = q.id and ((o.status = 'open' and q.full) or (o.status = 'done' and o.auto_done and not q.full))
            """, new { ids }, tx);
    }
}
