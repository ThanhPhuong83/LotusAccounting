-- 126: khai thuế — lưu tờ khai đã lập theo kỳ (lần đầu, bổ sung lần n), trạng thái nộp, mã giao dịch điện tử; thông tin cơ quan thuế quản lý,
-- tổ chức / cá nhân cung cấp dịch vụ thuế (đại lý thuế) cho phần thông tin chung của tờ khai.
create table if not exists tax_filings (
    id             serial primary key,
    company_id     int          not null references companies(id) on delete cascade,
    form           varchar(20)  not null check (form in ('01/GTGT', '05/KK-TNCN')),
    period_kind    char(1)      not null check (period_kind in ('M', 'Q')),
    year           int          not null check (year between 2000 and 2100),
    period         int          not null check (period between 1 and 12),   -- tháng 1–12 hoặc quý 1–4
    version        int          not null default 0 check (version >= 0),    -- 0 = lần đầu, n = bổ sung lần n
    values         jsonb        not null,
    warnings       jsonb,
    status         varchar(10)  not null default 'draft' check (status in ('draft', 'filed')),
    filed_at       date,
    transaction_no varchar(60),
    note           text,
    created_by     int,
    created_at     timestamptz  not null default now(),
    updated_at     timestamptz,
    unique (company_id, form, period_kind, year, period, version)
);

alter table companies add column if not exists tax_office_code varchar(10);
alter table companies add column if not exists tax_office_name varchar(200);
alter table companies add column if not exists tax_agent_tax_code varchar(20);
alter table companies add column if not exists tax_agent_name varchar(200);
alter table companies add column if not exists tax_agent_contract varchar(100);
alter table companies add column if not exists tax_signer varchar(150);
