-- 221: Trợ lý AI lập chứng từ — thêm loại thao tác (vẫn đề xuất → người hỏi duyệt → chạy bằng quyền người duyệt):
--   trade_update  sửa hoá đơn bán / mua / hàng bán trả lại / trả hàng mua đang NHÁP (giữ dấu thời điểm sửa như voucher_update);
--   order_draft   lập đơn đặt hàng (SO), đơn mua hàng (PO), báo giá (QT) ở trạng thái nháp.
--   trade_draft nhận thêm hàng bán bị trả lại (TL) / trả lại hàng mua (TM), có thể chỉ ra hoá đơn gốc.
alter table ai_actions drop constraint if exists ai_actions_kind_check;
alter table ai_actions add constraint ai_actions_kind_check
    check (kind in ('voucher_draft', 'voucher_update', 'trade_draft', 'trade_update', 'order_draft', 'partner_create', 'item_create'));
comment on column ai_actions.target_id is 'voucher_update / trade_update: chứng từ được sửa';
