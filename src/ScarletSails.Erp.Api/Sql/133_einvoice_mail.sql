-- 133: thiết lập email gửi hoá đơn điện tử — mẫu thư riêng (mail_templates kind 'einvoice'), CC, tự gửi người mua khi phát hành.
-- Sửa ràng buộc loại mẫu thư: thiếu 'invoice-request' (thư đề nghị nhà cung cấp gửi hoá đơn, 117) nên lưu mẫu đó bị lỗi.
alter table mail_templates drop constraint if exists mail_templates_kind_check;
alter table mail_templates add constraint mail_templates_kind_check
    check (kind in ('debt-reminder', 'other-reminder', 'prepay-reminder', 'invoice-request', 'einvoice'));

alter table einvoice_settings add column if not exists email_cc   varchar(300);
alter table einvoice_settings add column if not exists auto_email boolean not null default false;
