-- Hệ thống: tuỳ chọn theo đơn vị (một dòng / đơn vị; chưa có dòng = giá trị mặc định).
create table company_settings (
    company_id            int primary key references companies(id) on delete cascade,
    vat_period            char(1)        not null default 'M' check (vat_period in ('M','Q')),
    cit_rate              numeric(5,2)   not null default 20 check (cit_rate > 0 and cit_rate <= 50),
    noncash_threshold     numeric(18,2)  not null default 5000000 check (noncash_threshold > 0),
    large_cash_threshold  numeric(18,2)  not null default 20000000 check (large_cash_threshold > 0),
    draft_age_days        int            not null default 30 check (draft_age_days between 1 and 365),
    holidays              date[]         not null default '{}',
    updated_by            int,
    updated_at            timestamptz
);
