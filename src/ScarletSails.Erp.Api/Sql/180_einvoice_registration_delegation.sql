-- Mục 6 "Đăng ký ủy nhiệm lập hóa đơn" mẫu 01/ĐKTĐ-HĐĐT (Phụ lục III TT 91/2026/TT-BTC; khoản 3 Điều 9 TT 91):
-- tờ khai thay đổi thông tin khi ủy nhiệm / nhận ủy nhiệm lập hoá đơn — XML riêng (QĐ 1233/QĐ-CT Phần II mục I.2, LDKUNhiem 1 / 2).
-- delegation_role null = tờ khai đăng ký / thay đổi thông tin thông thường.
alter table einvoice_registrations
    add column if not exists delegation_role varchar(10),
    add column if not exists delegations jsonb not null default '[]'::jsonb;

alter table einvoice_registrations drop constraint if exists ck_einvoice_registrations_delegation_role;
alter table einvoice_registrations add constraint ck_einvoice_registrations_delegation_role
    check (delegation_role is null or (delegation_role in ('delegator', 'receiver') and kind = 'change'));
