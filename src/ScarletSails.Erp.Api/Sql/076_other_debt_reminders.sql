-- =====================================================================
-- 076_other_debt_reminders: nhắc nợ ngoài TK 131.
-- * Phải thu nội bộ (136) / phải thu khác (138, thường 1388): thư nhắc khoản quá hạn dùng chung mẫu thư nhắc nợ; tự nhắc khi bật
--   mail_settings.remind_other (cùng số ngày nhắc lại với nhắc nợ khách hàng remind_debt_days).
-- * Trả trước nhà cung cấp (dư Nợ 331 chưa trừ vào hoá đơn): số trả trước gán cho chứng từ trả tiền mới nhất trước; hạn giao hàng / hoá đơn
--   = vouchers.due_date của chứng từ trả tiền, trống thì ngày chứng từ + company_settings.prepay_days. Quá hạn thì nhắc nhà cung cấp giao hàng,
--   xuất hoá đơn hoặc hoàn tiền; tự nhắc khi bật mail_settings.remind_prepay (nhắc lại sau remind_prepay_days ngày).
-- Thư đã gửi ghi debt_reminders với TK tương ứng (136x / 138x / 331x).
-- =====================================================================

alter table company_settings add column prepay_days int not null default 30 check (prepay_days between 1 and 365);

alter table mail_settings add column remind_other boolean not null default false;
alter table mail_settings add column remind_prepay boolean not null default false;
alter table mail_settings add column remind_prepay_days int not null default 7 check (remind_prepay_days between 1 and 90);
