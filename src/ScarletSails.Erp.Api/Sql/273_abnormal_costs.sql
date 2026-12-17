-- =====================================================================
-- 273_abnormal_costs: nhân công, chi phí sản xuất chung cố định trên mức bình thường (TT 99/2025: Nợ 632 / Có 622, 627).
--   * company_settings.labor_excess_rate: % giờ công vượt giờ chuẩn còn coi là bình thường; trống = không gợi ý.
--   * overhead_fixed_accounts: TK 627 chi tiết (hoặc tài khoản cha) là chi phí chung cố định.
--   * normal_capacities: công suất bình thường một tháng theo giờ máy hoặc giờ công, của cả đơn vị (plant_id null) hoặc một nhà máy.
--   * costing_abnormal: phần kế toán xác nhận ghi 632 ở lần tính giá thành (cùng chứng từ với vật tư vượt mức, voucher3 của period_jobs).
-- =====================================================================

alter table company_settings add column labor_excess_rate numeric(7,2) check (labor_excess_rate >= 0);

create table overhead_fixed_accounts (
    company_id int         not null references companies(id) on delete cascade,
    account    varchar(20) not null,
    primary key (company_id, account)
);

create table normal_capacities (
    id         serial primary key,
    company_id int           not null references companies(id) on delete cascade,
    plant_id   int           references plants(id) on delete cascade,
    basis      varchar(7)    not null check (basis in ('machine', 'labor')),
    hours      numeric(12,2) not null check (hours > 0),
    note       varchar(500)
);
create unique index ux_normal_capacities on normal_capacities (company_id, coalesce(plant_id, 0));

create table costing_abnormal (
    id            serial primary key,
    period_job_id int           not null references period_jobs(id) on delete cascade,
    company_id    int           not null references companies(id) on delete cascade,
    year          int           not null,
    month         int           not null check (month between 1 and 12),
    kind          varchar(8)    not null check (kind in ('labor', 'overhead')),
    account       varchar(20)   not null,
    job_id        int,
    amount        numeric(18,2) not null check (amount > 0),
    reason        varchar(500)  not null
);
create index ix_costing_abnormal_run on costing_abnormal (period_job_id);

create trigger trg_change_log after insert or update or delete on normal_capacities for each row execute function erp_change_log('id', '', '');
