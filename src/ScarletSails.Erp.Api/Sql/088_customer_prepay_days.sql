-- =====================================================================
-- 088_customer_prepay_days: số ngày phải giao hàng / xuất hoá đơn cho khoản khách hàng trả trước (dư Có TK 131) khi chứng từ thu tiền không ghi
-- hạn riêng (vouchers.due_date). Quá hạn → Việc cần làm / email tóm tắt (nhắc nội bộ, không gửi thư cho khách).
-- =====================================================================

alter table company_settings add column customer_prepay_days int not null default 30 check (customer_prepay_days between 1 and 365);
