-- 259: in và gửi thư đơn hàng, báo giá cho đối tượng — mẫu thư riêng (mail_templates kind 'order'), lần gửi gần nhất ghi trên đơn.
alter table mail_templates drop constraint if exists mail_templates_kind_check;
alter table mail_templates add constraint mail_templates_kind_check
    check (kind in ('debt-reminder', 'other-reminder', 'prepay-reminder', 'invoice-request', 'einvoice', 'order'));

alter table orders add column if not exists emailed_at timestamptz;
alter table orders add column if not exists emailed_to varchar(200);
