-- 202: Báo cáo phân tích hẹn giờ gửi email. Người lập là chủ lịch — mỗi lần gửi xét lại quyền xem + xuất của người đó (mất quyền / bị khoá → tạm dừng lịch).
-- request = thân xuất như nút Excel (query không gồm từ ngày / đến ngày — tính theo kỳ lúc gửi), giờ theo giờ Việt Nam.
create table report_schedules (
    id           serial primary key,
    company_id   int          not null references companies(id) on delete cascade,
    user_id      int          not null references users(id) on delete cascade,
    report_code  varchar(80)  not null,
    name         varchar(150) not null,
    request      jsonb        not null,
    period       varchar(20)  not null,
    format       varchar(4)   not null check (format in ('xlsx', 'pdf')),
    frequency    varchar(10)  not null check (frequency in ('daily', 'weekly', 'monthly')),
    weekday      smallint     check (weekday between 1 and 7),
    month_day    smallint     check (month_day between 1 and 28),
    hour         smallint     not null check (hour between 0 and 23),
    recipients   text[]       not null,
    active       boolean      not null default true,
    next_run_at  timestamptz,
    last_run_at  timestamptz,
    last_status  varchar(10),
    last_error   text,
    created_at   timestamptz  not null default now(),
    updated_at   timestamptz  not null default now()
);
create index ix_report_schedules_due on report_schedules (next_run_at) where active;
create index ix_report_schedules_user on report_schedules (company_id, user_id);

create table report_schedule_runs (
    id           bigserial primary key,
    schedule_id  int          not null references report_schedules(id) on delete cascade,
    at           timestamptz  not null default now(),
    manual       boolean      not null default false,
    status       varchar(10)  not null check (status in ('sent', 'failed', 'paused')),
    period_from  date,
    period_to    date,
    rows         int,
    sent_to      int          not null default 0,
    error        text
);
create index ix_report_schedule_runs on report_schedule_runs (schedule_id, at desc);

-- Không gắn nhật ký thay đổi theo trường (mỗi lần gửi đổi last_run_at / next_run_at): thêm / sửa / xoá lịch ghi audit_log.
