-- 109: hợp đồng mua / bán — giá trị hợp đồng (VND, gồm thuế GTGT), thời hạn, trạng thái; đơn hàng / báo giá và chứng từ mua bán gắn hợp đồng
-- để theo dõi đã đặt hàng, đã xuất / nhận hoá đơn, đã thu / chi, còn lại và cảnh báo hết hạn. Số đã thực hiện trước khi dùng phần mềm nhập tay.
create table if not exists contracts (
    id             serial primary key,
    company_id     int           not null references companies(id) on delete cascade,
    kind           varchar(10)   not null check (kind in ('sale', 'purchase')),
    code           varchar(50)   not null,
    name           varchar(300)  not null,
    partner_id     int           not null references partners(id),
    sign_date      date          not null,
    start_date     date,
    end_date       date,
    value          numeric(18,2) not null default 0 check (value >= 0),
    prior_invoiced numeric(18,2) not null default 0 check (prior_invoiced >= 0),
    prior_paid     numeric(18,2) not null default 0 check (prior_paid >= 0),
    status         varchar(12)   not null default 'active' check (status in ('active', 'done', 'cancelled')),
    job_id         int           references jobs(id) on delete set null,
    payment_terms  varchar(500),
    note           varchar(1000),
    created_by     int,
    created_at     timestamptz   not null default now(),
    updated_by     int,
    updated_at     timestamptz,
    unique (company_id, code),
    check (end_date is null or start_date is null or end_date >= start_date)
);
create index if not exists ix_contracts_company_partner on contracts(company_id, partner_id);

alter table vouchers add column if not exists contract_id int references contracts(id);
alter table orders   add column if not exists contract_id int references contracts(id);
create index if not exists ix_vouchers_contract on vouchers(contract_id) where contract_id is not null;
create index if not exists ix_orders_contract on orders(contract_id) where contract_id is not null;
