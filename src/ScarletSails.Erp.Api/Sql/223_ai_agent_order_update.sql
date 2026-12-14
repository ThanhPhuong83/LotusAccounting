-- 223: Trợ lý AI lập chứng từ — sửa đơn đặt hàng / đơn mua hàng / báo giá đang nháp (order_update; giữ dấu thời điểm sửa như voucher_update / trade_update);
--   phiếu nhập kho (NK) / xuất kho (XK) nháp đi theo thao tác trade_draft / trade_update.
alter table ai_actions drop constraint if exists ai_actions_kind_check;
alter table ai_actions add constraint ai_actions_kind_check
    check (kind in ('voucher_draft', 'voucher_update', 'trade_draft', 'trade_update', 'order_draft', 'order_update', 'partner_create', 'item_create'));
comment on column ai_actions.target_id is 'voucher_update / trade_update: chứng từ được sửa; order_update: đơn hàng được sửa';
