-- 171: đồng bộ hoá đơn điện tử với nhà cung cấp.
-- Bản thể hiện PDF theo mẫu của nhà cung cấp; trạng thái thanh toán đã gửi nhà cung cấp; tự tra mã cơ quan thuế / trạng thái thanh toán định kỳ
-- (tham số của đơn vị); cảnh báo chứng thư số (khai trên tờ khai 01/ĐKTĐ-HĐĐT) sắp hết hạn.

alter table einvoices add column if not exists provider_pdf      bytea;
alter table einvoices add column if not exists provider_paid     boolean;      -- null = chưa gửi / nhà cung cấp không theo dõi
alter table einvoices add column if not exists provider_paid_at  timestamptz;

-- Hoá đơn đã phát hành qua nhà cung cấp thật trước 171 đều gửi "chưa thanh toán".
update einvoices set provider_paid = false
where provider not in ('none', 'sandbox') and status in ('sent', 'issued', 'accepted', 'replaced') and provider_paid is null;

alter table einvoice_settings add column if not exists auto_refresh       boolean not null default false;
alter table einvoice_settings add column if not exists refresh_days       int     not null default 30;
alter table einvoice_settings add column if not exists payment_sync       boolean not null default false;
alter table einvoice_settings add column if not exists payment_sync_days  int     not null default 365;
alter table einvoice_settings add column if not exists cert_warn_days     int     not null default 30;

alter table einvoice_settings drop constraint if exists ck_einvoice_settings_sync;
alter table einvoice_settings add constraint ck_einvoice_settings_sync check (
    refresh_days between 1 and 365 and payment_sync_days between 1 and 1095 and cert_warn_days between 0 and 365);

create index if not exists ix_einvoices_sync on einvoices (company_id, status, issue_date) where provider not in ('none', 'sandbox');
