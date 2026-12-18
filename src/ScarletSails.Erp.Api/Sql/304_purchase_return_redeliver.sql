-- =====================================================================
-- 304_purchase_return_redeliver: trả lại hàng mua, nhà cung cấp giao bù (người dùng chọn 18/12/2026).
--   Phiếu trả lại hàng mua (TM) đánh dấu giao bù: dòng trả lại gắn dòng đơn mua của dòng hoá đơn gốc (trade_lines.order_line_id)
--   và được tính ÂM vào đã nhận / đã lập hoá đơn của đơn → đơn mở lại phần còn phải nhận. Không đánh dấu: đơn giữ nguyên như trước.
--   Mọi chỗ cộng số lượng chứng từ theo dòng đơn dùng trade_order_qty(loại chứng từ, số lượng).
-- =====================================================================
alter table vouchers add column redeliver boolean not null default false;

create function trade_order_qty(voucher_type text, quantity numeric) returns numeric
    language sql immutable as $$ select case when voucher_type = 'TM' then -quantity else quantity end $$;
