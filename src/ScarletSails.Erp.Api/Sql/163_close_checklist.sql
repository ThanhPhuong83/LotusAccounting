-- =====================================================================
-- 163_close_checklist: danh mục việc khoá sổ cuối kỳ.
--   * Mẫu việc của đơn vị (close_task_templates): nhóm, tên, hướng dẫn, người phụ trách, người duyệt (khác người phụ trách), hạn, tần suất (hằng tháng /
--     cuối quý / cuối năm), bắt buộc trước khoá sổ, gắn nghiệp vụ cuối kỳ (link_type 'job', link_key = mã nghiệp vụ) hoặc mục kiểm tra trước khoá
--     ('check', link_key = mã mục), màn hình xử lý; việc phụ thuộc (close_task_template_deps, không vòng).
--     Hạn: due_mode 'workday' = due_offset ngày làm việc tính từ ngày làm việc cuối tháng (0 = ngày làm việc cuối tháng, âm = trước, dương = sau);
--     'calendar' = ngày due_day của tháng thứ due_months sau tháng của kỳ (quá số ngày của tháng thì lấy ngày cuối tháng), trùng ngày nghỉ thì lùi sang
--     ngày làm việc kế tiếp. Ngày làm việc: company_settings.close_work_days (T2..CN) trừ ngày nghỉ lễ của đơn vị (company_settings.holidays).
--   * Danh mục của kỳ (close_checklists, một / đơn vị / tháng) sinh từ mẫu (chụp nội dung mẫu), sửa / thêm / bỏ riêng cho kỳ; close_tasks.year / month
--     chép từ danh mục (khoá theo kỳ khoá sổ — tệp đính kèm, nhật ký). Trạng thái: todo → in_progress → review (có người duyệt) → done; na = không áp
--     dụng (phải có lý do). auto = do hệ thống hoàn thành theo nghiệp vụ / mục kiểm tra gắn kèm.
--   * close_task_events: nhật ký đổi trạng thái (user_id null = hệ thống), ghi chú / lý do.
--   * company_settings.close_remind_days (báo sắp đến hạn trước N ngày), close_require_checklist (khoá sổ phải có danh mục của kỳ khi đơn vị có mẫu
--     áp dụng cho tháng đó).
--   * attachments.close_task_id: bằng chứng hoàn thành (biên bản đối chiếu, sao kê…).
-- =====================================================================

alter table company_settings add column if not exists close_work_days char(7) not null default '1111100'
    check (close_work_days ~ '^[01]{7}$' and close_work_days like '%1%');
alter table company_settings add column if not exists close_remind_days int not null default 2 check (close_remind_days between 0 and 30);
alter table company_settings add column if not exists close_require_checklist boolean not null default false;

create table if not exists close_task_templates (
    id               serial primary key,
    company_id       int           not null references companies(id) on delete cascade,
    sort_order       int           not null default 0,
    group_name       varchar(100)  not null,
    title            varchar(200)  not null,
    description      text,
    owner_user_id    int           references users(id) on delete set null,
    approver_user_id int           references users(id) on delete set null,
    frequency        varchar(10)   not null default 'monthly' check (frequency in ('monthly', 'quarterly', 'yearly')),
    due_mode         varchar(10)   not null default 'workday' check (due_mode in ('workday', 'calendar')),
    due_offset       int           not null default 0 check (due_offset between -31 and 62),
    due_day          int           check (due_day between 1 and 31),
    due_months       int           not null default 1 check (due_months between 0 and 12),
    required         boolean       not null default true,
    link_type        varchar(10)   check (link_type in ('job', 'check')),
    link_key         varchar(40),
    route            varchar(100),
    is_active        boolean       not null default true,
    created_by       int,
    created_at       timestamptz   not null default now(),
    updated_by       int,
    updated_at       timestamptz,
    constraint close_tpl_link check ((link_type is null) = (link_key is null)),
    constraint close_tpl_due check (due_mode = 'workday' or due_day is not null),
    constraint close_tpl_people check (approver_user_id is null or owner_user_id is null or approver_user_id <> owner_user_id)
);
create index if not exists ix_close_tpl_company on close_task_templates (company_id, sort_order);

create table if not exists close_task_template_deps (
    template_id   int not null references close_task_templates(id) on delete cascade,
    depends_on_id int not null references close_task_templates(id) on delete cascade,
    primary key (template_id, depends_on_id),
    check (template_id <> depends_on_id)
);

create table if not exists close_checklists (
    id           serial primary key,
    company_id   int          not null references companies(id) on delete cascade,
    year         int          not null check (year between 2000 and 2100),
    month        int          not null check (month between 1 and 12),
    generated_by int,
    generated_at timestamptz  not null default now(),
    unique (company_id, year, month)
);

create table if not exists close_tasks (
    id               serial primary key,
    company_id       int           not null references companies(id) on delete cascade,
    checklist_id     int           not null references close_checklists(id) on delete cascade,
    year             int           not null,
    month            int           not null,
    template_id      int           references close_task_templates(id) on delete set null,
    sort_order       int           not null default 0,
    group_name       varchar(100)  not null,
    title            varchar(200)  not null,
    description      text,
    owner_user_id    int           references users(id) on delete set null,
    approver_user_id int           references users(id) on delete set null,
    due_date         date          not null,
    required         boolean       not null default true,
    link_type        varchar(10)   check (link_type in ('job', 'check')),
    link_key         varchar(40),
    route            varchar(100),
    status           varchar(12)   not null default 'todo' check (status in ('todo', 'in_progress', 'review', 'done', 'na')),
    auto             boolean       not null default false,
    started_at       timestamptz,
    completed_at     timestamptz,
    completed_by     int,
    approved_at      timestamptz,
    approved_by      int,
    na_reason        text,
    note             text,
    updated_at       timestamptz   not null default now(),
    constraint close_task_link check ((link_type is null) = (link_key is null)),
    constraint close_task_people check (approver_user_id is null or owner_user_id is null or approver_user_id <> owner_user_id),
    constraint close_task_na check (status <> 'na' or na_reason is not null)
);
create index if not exists ix_close_tasks_checklist on close_tasks (checklist_id, sort_order);
create index if not exists ix_close_tasks_open on close_tasks (company_id, due_date) where status not in ('done', 'na');
create unique index if not exists ux_close_tasks_template on close_tasks (checklist_id, template_id) where template_id is not null;

create table if not exists close_task_deps (
    task_id       int not null references close_tasks(id) on delete cascade,
    depends_on_id int not null references close_tasks(id) on delete cascade,
    primary key (task_id, depends_on_id),
    check (task_id <> depends_on_id)
);
create index if not exists ix_close_task_deps_on on close_task_deps (depends_on_id);

create table if not exists close_task_events (
    id          bigserial primary key,
    task_id     int          not null references close_tasks(id) on delete cascade,
    at          timestamptz  not null default now(),
    user_id     int,
    action      varchar(20)  not null,
    from_status varchar(12),
    to_status   varchar(12),
    note        text
);
create index if not exists ix_close_task_events_task on close_task_events (task_id, id);

alter table attachments add column if not exists close_task_id int references close_tasks(id) on delete cascade;
alter table attachments drop constraint if exists attachments_one_owner;
alter table attachments add constraint attachments_one_owner
    check (num_nonnulls(voucher_id, order_id, asset_id, loan_id, partner_id, cash_request_id, job_id, qc_inspection_id, close_task_id) = 1);
create index if not exists ix_attachments_close_task on attachments (close_task_id) where close_task_id is not null;
