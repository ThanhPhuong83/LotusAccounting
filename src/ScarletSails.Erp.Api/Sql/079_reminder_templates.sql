-- =====================================================================
-- 079_reminder_templates: mẫu thư riêng cho từng loại thư nhắc (cùng bảng mail_templates, nhiều mức theo số ngày quá hạn).
-- * debt-reminder   : nhắc nợ khách hàng (TK 131) — như cũ.
-- * other-reminder  : nhắc khoản phải thu nội bộ (136) / phải thu khác (138) quá hạn — trước đây dùng chung mẫu nhắc nợ khách hàng.
-- * prepay-reminder : nhắc nhà cung cấp giao hàng / xuất hoá đơn cho khoản đã trả trước (dư Nợ 331) quá hạn — trước đây thư cố định.
-- Chưa soạn mẫu loại nào thì dùng mẫu mặc định của phần mềm cho loại đó.
-- =====================================================================

alter table mail_templates drop constraint mail_templates_kind_check;
alter table mail_templates add constraint mail_templates_kind_check
    check (kind in ('debt-reminder', 'other-reminder', 'prepay-reminder'));
