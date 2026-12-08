-- Hạn mức nợ theo nhóm khách: dùng cho khách trong nhóm chưa đặt hạn mức riêng.
-- Kiểm hạn mức cộng cả phần chưa lập hoá đơn của các đơn bán đang mở (tắt được ở Tuỳ chọn hạn mức nợ).
alter table partner_groups add column credit_limit numeric(18,2) check (credit_limit is null or credit_limit >= 0);
alter table credit_settings add column include_orders boolean not null default true;
