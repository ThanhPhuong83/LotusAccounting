-- =====================================================================
-- 303_order_auto_done: đơn mua / đơn bán tự "Hoàn thành" khi đủ (người dùng chọn 18/12/2026).
--   Mọi dòng đơn đã nhận / giao đủ và lập hoá đơn đủ theo chứng từ đã ghi sổ → đơn Đang thực hiện tự chuyển Hoàn thành, auto_done = true.
--   Chứng từ bỏ ghi / xoá / sửa làm thiếu → đơn tự hoàn thành (auto_done) mở lại. Người dùng đổi trạng thái tay: auto_done = false, giữ nguyên.
--   Đơn đang mở mà đã đủ từ trước được chuyển luôn (đánh dấu tự hoàn thành, mở lại được nếu chứng từ đổi).
-- =====================================================================
alter table orders add column auto_done boolean not null default false;

with q as (
    select o.id, bool_and(x.delivered >= ol.quantity and x.invoiced >= ol.quantity) as full
    from orders o join order_lines ol on ol.order_id = o.id
    cross join lateral (
        select coalesce(sum(t.quantity) filter (where not v.is_delivery), 0) as invoiced,
               coalesce(sum(t.quantity) filter (where t.delivery_line_id is null), 0) as delivered
        from trade_lines t join vouchers v on v.id = t.voucher_id
        where t.order_line_id = ol.id and v.status = 'posted') x
    where o.kind in ('PO', 'SO') and o.status = 'open'
    group by o.id)
update orders o set status = 'done', auto_done = true from q where o.id = q.id and q.full;
