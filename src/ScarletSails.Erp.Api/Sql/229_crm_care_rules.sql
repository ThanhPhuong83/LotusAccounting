-- CRM: quy tắc chăm sóc tự động (230). Mỗi quy tắc: sự kiện kích hoạt + số ngày → tạo việc chăm sóc (crm_activities) giao cho người phụ trách.
-- Chỉ xét sự kiện có ngày kích hoạt từ start_date (không tạo dồn cho dữ liệu cũ). crm_care_log chặn tạo trùng cùng sự kiện (rule_id, ref_key).
create table if not exists crm_care_rules (
    id               serial primary key,
    company_id       int          not null references companies(id) on delete cascade,
    name             varchar(150) not null,
    trigger          varchar(20)  not null check (trigger in ('no_purchase', 'after_invoice', 'birthday', 'case_resolved', 'contract_end')),
    days             int          not null check (days between 0 and 3650),
    partner_group_id int          references partner_groups(id) on delete set null,
    activity_kind    varchar(10)  not null default 'call' check (activity_kind in ('call', 'meeting', 'email', 'task', 'note')),
    subject          varchar(250) not null,
    assign_mode      varchar(10)  not null default 'fixed' check (assign_mode in ('fixed', 'owner')),
    user_id          int          not null references users(id),
    due_days         int          not null default 0 check (due_days between 0 and 90),
    due_hour         int          not null default 9 check (due_hour between 0 and 23),
    start_date       date         not null default current_date,
    is_active        boolean      not null default true,
    created_by       int          references users(id) on delete set null,
    created_at       timestamptz  not null default now(),
    updated_at       timestamptz  not null default now()
);
create index if not exists ix_crm_care_rules_company on crm_care_rules(company_id);
-- Lần chạy / số việc đã tạo lấy từ crm_care_log (không cập nhật dòng quy tắc mỗi lần chạy → không làm đầy nhật ký thay đổi).

create table if not exists crm_care_log (
    id          bigserial primary key,
    rule_id     int         not null references crm_care_rules(id) on delete cascade,
    ref_key     varchar(60) not null,
    partner_id  int         references partners(id) on delete cascade,
    activity_id int         references crm_activities(id) on delete set null,
    created_at  timestamptz not null default now(),
    unique (rule_id, ref_key)
);
create index if not exists ix_crm_care_log_rule on crm_care_log(rule_id, created_at);

create trigger trg_change_log after insert or update or delete on crm_care_rules
    for each row execute function erp_change_log('id', '', '');
