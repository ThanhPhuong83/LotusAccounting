-- =====================================================================
-- 005: Dự án (mở rộng vụ việc), ngân sách, CRM, hạch toán lương từ HRM (đợt 4a).
-- =====================================================================

-- Dự án = vụ việc (jobs): bút toán đã gắn job_id nên doanh thu/chi phí dự án lấy thẳng từ sổ cái.
alter table jobs
    add column partner_id     int references partners(id),
    add column manager        varchar(150),
    add column contract_value numeric(18,2) not null default 0,
    add column status         varchar(12)   not null default 'active' check (status in ('planned','active','done','cancelled')),
    add column note           text;

-- Ngân sách: mỗi dòng = một TK (tiền tố, vd 642 gồm 6421…6428) [± một dự án] × 12 tháng.
create table budgets (
    id         serial primary key,
    company_id int          not null references companies(id) on delete cascade,
    year       int          not null,
    name       varchar(150) not null,
    is_active  boolean      not null default true,   -- bản đang dùng để so sánh thực hiện
    note       text,
    created_at timestamptz  not null default now(),
    unique (company_id, year, name)
);

create table budget_lines (
    id        serial primary key,
    budget_id int           not null references budgets(id) on delete cascade,
    line_no   int           not null,
    account   varchar(20)   not null,
    job_id    int references jobs(id),
    label     varchar(200),
    m1  numeric(18,2) not null default 0, m2  numeric(18,2) not null default 0, m3  numeric(18,2) not null default 0,
    m4  numeric(18,2) not null default 0, m5  numeric(18,2) not null default 0, m6  numeric(18,2) not null default 0,
    m7  numeric(18,2) not null default 0, m8  numeric(18,2) not null default 0, m9  numeric(18,2) not null default 0,
    m10 numeric(18,2) not null default 0, m11 numeric(18,2) not null default 0, m12 numeric(18,2) not null default 0
);
create index ix_budget_lines_budget on budget_lines (budget_id);

-- ---------- CRM ----------
create table crm_opportunities (
    id              serial primary key,
    company_id      int           not null references companies(id) on delete cascade,
    code            varchar(30)   not null,
    name            varchar(250)  not null,
    partner_id      int references partners(id),
    contact_name    varchar(150),               -- khách tiềm năng chưa có trong danh mục
    company_name    varchar(250),
    phone           varchar(50),
    email           varchar(150),
    source          varchar(50),
    stage           varchar(12)   not null default 'new'
                    check (stage in ('new','qualified','proposal','negotiation','won','lost')),
    expected_value  numeric(18,2) not null default 0,
    probability     int           not null default 10 check (probability between 0 and 100),
    expected_close  date,
    owner_id        int references users(id),
    order_id        int references orders(id) on delete set null,
    lost_reason     text,
    note            text,
    created_by      int,
    created_at      timestamptz   not null default now(),
    updated_at      timestamptz,
    closed_at       timestamptz,
    unique (company_id, code)
);
create index ix_crm_opp_stage on crm_opportunities (company_id, stage);

create table crm_activities (
    id             serial primary key,
    company_id     int          not null references companies(id) on delete cascade,
    opportunity_id int references crm_opportunities(id) on delete cascade,
    partner_id     int references partners(id),
    kind           varchar(10)  not null check (kind in ('call','meeting','email','task','note')),
    subject        varchar(250) not null,
    due_at         timestamptz,
    done           boolean      not null default false,
    note           text,
    user_id        int references users(id),
    created_at     timestamptz  not null default now()
);
create index ix_crm_act_opp on crm_activities (opportunity_id);

-- ---------- Hạch toán lương ----------
-- Bộ phận (theo mã/tên phòng ban bên HRM) → TK chi phí lương, vụ việc.
create table payroll_mappings (
    id              serial primary key,
    company_id      int          not null references companies(id) on delete cascade,
    department      varchar(150) not null,
    expense_account varchar(20)  not null,
    job_id          int references jobs(id),
    unique (company_id, department)
);

-- Mỗi tháng một bảng tổng hợp lương; hạch toán thành chứng từ hệ thống LG (lập lại khi nhận lại bảng).
create table payroll_batches (
    id          serial primary key,
    company_id  int           not null references companies(id) on delete cascade,
    year        int           not null,
    month       int           not null check (month between 1 and 12),
    source      varchar(10)   not null check (source in ('excel','api','manual')),
    voucher_id  bigint references vouchers(id) on delete set null,
    total_gross numeric(18,2) not null default 0,
    total_net   numeric(18,2) not null default 0,
    created_by  int,
    created_at  timestamptz   not null default now(),
    unique (company_id, year, month)
);

create table payroll_batch_lines (
    id             serial primary key,
    batch_id       int           not null references payroll_batches(id) on delete cascade,
    department     varchar(150)  not null,
    headcount      int           not null default 0,
    gross          numeric(18,2) not null default 0,  -- tổng thu nhập tính vào chi phí
    emp_si         numeric(18,2) not null default 0,  -- NLĐ đóng BHXH
    emp_hi         numeric(18,2) not null default 0,  -- NLĐ đóng BHYT
    emp_ui         numeric(18,2) not null default 0,  -- NLĐ đóng BHTN
    pit            numeric(18,2) not null default 0,  -- thuế TNCN khấu trừ
    other_deduct   numeric(18,2) not null default 0,  -- khấu trừ khác (tạm ứng, đoàn phí…) → Có 141/3388
    co_si          numeric(18,2) not null default 0,  -- DN đóng BHXH
    co_hi          numeric(18,2) not null default 0,
    co_ui          numeric(18,2) not null default 0,
    co_union       numeric(18,2) not null default 0,  -- KPCĐ
    net            numeric(18,2) not null default 0   -- thực lĩnh = gross − khấu trừ
);

-- Khoá gọi API tích hợp (HRM đẩy bảng lương sang). Chỉ lưu băm SHA-256.
create table api_keys (
    id         serial primary key,
    company_id int          not null references companies(id) on delete cascade,
    name       varchar(100) not null,
    key_hash   char(64)     not null unique,
    prefix     varchar(12)  not null,
    scopes     text[]       not null default '{}',
    is_active  boolean      not null default true,
    created_by int,
    created_at timestamptz  not null default now(),
    last_used  timestamptz
);
