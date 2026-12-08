-- Chứng từ định kỳ tự lập: chương trình chạy nền lập các kỳ có ngày lập sau auto_after và đến hôm nay.
-- auto_after = mốc đã tự lập tới (bật tự lập: hôm qua; lập xong kỳ nào: ngày kỳ đó) → xoá chứng từ đã tự lập thì không bị lập lại.
alter table voucher_templates add column auto_generate boolean not null default false;
alter table voucher_templates add column auto_after date;
alter table voucher_templates add column updated_by int;
alter table voucher_templates add column auto_error text;
alter table voucher_templates add column auto_error_at timestamptz;

alter table voucher_template_runs add column auto boolean not null default false;
