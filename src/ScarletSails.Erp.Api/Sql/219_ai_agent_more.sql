-- 219: Trợ lý AI lập chứng từ — thêm loại thao tác (vẫn đề xuất → người hỏi duyệt → chạy bằng quyền người duyệt):
--   voucher_update  sửa chứng từ tiền / phiếu kế toán đang NHÁP (giữ dấu thời điểm sửa lúc đề xuất — chứng từ bị sửa / ghi sổ sau đó thì không duyệt được);
--   trade_draft     lập hoá đơn bán (HD) / mua (MH) nháp;
--   partner_create  thêm đối tượng; item_create  thêm mặt hàng.
--   Chứng từ tiền nhận ngoại tệ (tỷ giá do người dùng / mô hình nêu, mức tối đa so theo VND).
alter table ai_actions drop constraint if exists ai_actions_kind_check;
alter table ai_actions add constraint ai_actions_kind_check
    check (kind in ('voucher_draft', 'voucher_update', 'trade_draft', 'partner_create', 'item_create'));
alter table ai_actions add column if not exists target_id bigint;
alter table ai_actions add column if not exists target_stamp timestamptz;
comment on column ai_actions.target_id is 'voucher_update: chứng từ được sửa';
comment on column ai_actions.target_stamp is 'voucher_update: updated_at (hoặc created_at) của chứng từ lúc đề xuất';
comment on column ai_actions.result_id is 'Chứng từ / đối tượng / mặt hàng được lập (theo kind)';
