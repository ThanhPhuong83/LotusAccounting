-- =====================================================================
-- 106_approval_orders: đơn đặt hàng / đơn mua hàng / báo giá theo quy trình phê duyệt nhiều cấp.
--   approval_rules.doc_kind thêm 'order' (doc_types: SO / PO / QT); approval_requests.order_id.
--   Đơn khớp quy trình phải có lần duyệt xong với số tiền (VND) >= tổng tiền đơn trước khi lập hoá đơn từ đơn (trigger trên vouchers.order_id)
--   và — báo giá — trước khi lập đơn đặt hàng (kiểm ở máy chủ khi lưu đơn).
-- =====================================================================

alter table approval_rules drop constraint approval_rules_doc_kind_check;
alter table approval_rules add constraint approval_rules_doc_kind_check check (doc_kind in ('voucher', 'cash_request', 'order'));

alter table approval_requests add column order_id int references orders(id) on delete cascade;
alter table approval_requests drop constraint approval_requests_check;
alter table approval_requests add constraint approval_requests_doc_check
    check (num_nonnulls(voucher_id, cash_request_id, order_id) = 1);
create index ix_approval_requests_order on approval_requests (order_id) where order_id is not null;
create unique index ux_approval_pending_order on approval_requests (order_id) where status = 'pending' and order_id is not null;

-- Đơn không thuộc quy trình nào, hoặc đã duyệt xong với số tiền >= tổng tiền hiện tại (VND).
create function approval_order_ok(p_order int) returns boolean
language sql stable as $$
    select approval_rule_for(o.company_id, 'order', o.kind, round(o.total_amount * o.exchange_rate)) is null
        or exists (select 1 from approval_requests a where a.order_id = o.id and a.status = 'approved'
                   and a.amount >= round(o.total_amount * o.exchange_rate))
    from orders o where o.id = p_order
$$;

create function vouchers_order_approval_check() returns trigger
language plpgsql as $$
begin
    if not coalesce(approval_order_ok(new.order_id), true) then
        raise exception using errcode = 'ER001',
            message = format('Đơn %s cần được duyệt theo quy trình trước khi lập hoá đơn — mở đơn, bấm Gửi duyệt.',
                             (select order_no from orders where id = new.order_id));
    end if;
    return null;
end
$$;

-- Chỉ khi gắn đơn mới (lập hoá đơn từ đơn / đổi đơn) — sửa hoá đơn cũ đã gắn đơn không bị chặn.
create trigger trg_vouchers_order_approval_ins after insert on vouchers
    for each row when (new.order_id is not null) execute function vouchers_order_approval_check();
create trigger trg_vouchers_order_approval_upd after update of order_id on vouchers
    for each row when (new.order_id is not null and new.order_id is distinct from old.order_id) execute function vouchers_order_approval_check();
