-- =====================================================================
-- 146_after_sales: dịch vụ sau bán.
--   warranty_claims mở rộng thành phiếu dịch vụ: loại (bảo hành / sửa chữa / bảo trì / lắp đặt), thiết bị theo serial hoặc mặt hàng, kỹ thuật viên, mức ưu tiên,
--     hạn xử lý, tiền công dự kiến, diện chi trả (warranty = còn bảo hành, contract = theo hợp đồng dịch vụ, paid = tính phí), hợp đồng + kỳ bảo trì.
--   service_contracts: hợp đồng dịch vụ / bảo trì với khách — thời hạn, phí, chu kỳ bảo trì (tháng; 0 = không định kỳ); service_contract_serials: thiết bị
--     (serial) được phục vụ theo hợp đồng.
--   vouchers.service_ticket_id: phiếu xuất linh kiện / hoá đơn tính phí lập theo phiếu dịch vụ (chi phí, doanh thu của phiếu).
-- =====================================================================

create table if not exists service_contracts (
    id              serial primary key,
    company_id      int           not null references companies(id) on delete cascade,
    code            varchar(30)   not null,
    name            text          not null,
    partner_id      int           not null references partners(id),
    start_date      date          not null,
    end_date        date          not null,
    interval_months int           not null default 0 check (interval_months between 0 and 60),
    fee             numeric(18,2) not null default 0 check (fee >= 0),
    note            text,
    is_active       boolean       not null default true,
    created_by      int,
    created_at      timestamptz   not null default now(),
    unique (company_id, code),
    check (end_date >= start_date)
);

create table if not exists service_contract_serials (
    contract_id int    not null references service_contracts(id) on delete cascade,
    serial_id   bigint not null references serials(id),
    primary key (contract_id, serial_id)
);

alter table warranty_claims alter column serial_id drop not null;
alter table warranty_claims add column if not exists kind varchar(12) not null default 'warranty'
    check (kind in ('warranty', 'repair', 'maintenance', 'install'));
alter table warranty_claims add column if not exists item_id int references items(id);
alter table warranty_claims add column if not exists technician_id int references partners(id);
alter table warranty_claims add column if not exists priority varchar(8) not null default 'normal' check (priority in ('low', 'normal', 'high', 'urgent'));
alter table warranty_claims add column if not exists due_date date;
alter table warranty_claims add column if not exists contract_id int references service_contracts(id);
alter table warranty_claims add column if not exists planned_date date;
alter table warranty_claims add column if not exists labor_amount numeric(18,2) not null default 0 check (labor_amount >= 0);
alter table warranty_claims add column if not exists coverage varchar(10) not null default 'paid' check (coverage in ('warranty', 'contract', 'paid'));
update warranty_claims set coverage = case when in_warranty then 'warranty' else 'paid' end;
alter table warranty_claims add constraint warranty_claims_subject_check check (serial_id is not null or item_id is not null or contract_id is not null);
create unique index if not exists ux_warranty_claims_visit on warranty_claims (contract_id, planned_date) where planned_date is not null;

alter table vouchers add column if not exists service_ticket_id int references warranty_claims(id) on delete set null;
create index if not exists ix_vouchers_service_ticket on vouchers (service_ticket_id) where service_ticket_id is not null;
