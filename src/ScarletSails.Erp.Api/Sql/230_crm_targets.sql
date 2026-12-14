-- CRM: chỉ tiêu doanh số (231). Kỳ: tháng / quý / năm. Đối tượng: đơn vị, nhân viên bán hàng (partners là nhân viên — vouchers.salesperson_id),
-- người phụ trách CRM (users), nhóm bán hàng (crm_teams). Thước đo: revenue = doanh thu thuần HD − TL đã ghi sổ (đơn vị / nhân viên bán hàng);
-- won_value = giá trị cơ hội thắng theo ngày chốt (đơn vị / người phụ trách / nhóm).
create table if not exists crm_targets (
    id           serial primary key,
    company_id   int           not null references companies(id) on delete cascade,
    year         int           not null check (year between 2000 and 2100),
    period_kind  varchar(10)   not null check (period_kind in ('month', 'quarter', 'year')),
    period_no    int           not null check (period_no between 1 and 12),
    scope        varchar(12)   not null check (scope in ('company', 'salesperson', 'owner', 'team')),
    subject_id   int,
    metric       varchar(12)   not null check (metric in ('revenue', 'won_value')),
    amount       numeric(18,0) not null check (amount > 0),
    note         varchar(250),
    created_by   int           references users(id) on delete set null,
    created_at   timestamptz   not null default now(),
    updated_at   timestamptz   not null default now(),
    check ((scope = 'company') = (subject_id is null))
);
create unique index if not exists ux_crm_targets on crm_targets(company_id, year, period_kind, period_no, scope, coalesce(subject_id, 0), metric);

create trigger trg_change_log after insert or update or delete on crm_targets
    for each row execute function erp_change_log('id', '', '');
