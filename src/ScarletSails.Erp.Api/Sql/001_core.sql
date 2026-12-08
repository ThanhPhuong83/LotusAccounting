-- =====================================================================
-- 001_core: lõi hệ thống + kế toán tổng hợp (đợt 1)
-- Quy ước: tên bảng/cột chữ thường, snake_case (Postgres không cần bọc ngoặc).
-- Số tiền numeric(18,2); tiền VND luôn được làm tròn 0 số lẻ ở tầng ứng dụng.
-- =====================================================================

-- ---------- Hệ thống ----------
create table companies (
    id               serial primary key,
    code             varchar(20)  not null unique,
    name             varchar(250) not null,
    tax_code         varchar(20),
    address          text,
    phone            varchar(50),
    email            varchar(150),
    director         varchar(150),
    chief_accountant varchar(150),
    cashier          varchar(150),
    base_currency    char(3)      not null default 'VND',
    start_date       date         not null,          -- ngày bắt đầu dùng phần mềm = ngày số dư đầu kỳ
    is_active        boolean      not null default true,
    created_at       timestamptz  not null default now()
);

create table roles (
    id          serial primary key,
    code        varchar(40)  not null unique,
    name        varchar(150) not null,
    permissions text[]       not null default '{}',
    is_system   boolean      not null default false
);

create table users (
    id            serial primary key,
    username      varchar(60)  not null unique,
    full_name     varchar(150) not null,
    email         varchar(150),
    password_hash text         not null,
    is_admin      boolean      not null default false,
    is_active     boolean      not null default true,
    role_id       int references roles(id),
    created_at    timestamptz  not null default now(),
    last_login_at timestamptz
);

create table user_companies (
    user_id    int not null references users(id) on delete cascade,
    company_id int not null references companies(id) on delete cascade,
    primary key (user_id, company_id)
);

create table audit_log (
    id         bigserial primary key,
    company_id int,
    user_id    int,
    action     varchar(40)  not null,
    entity     varchar(60)  not null,
    entity_id  varchar(60),
    detail     text,
    at         timestamptz  not null default now()
);
create index ix_audit_log_entity on audit_log (entity, entity_id);

create table saved_filters (
    id         serial primary key,
    user_id    int not null references users(id) on delete cascade,
    company_id int not null references companies(id) on delete cascade,
    screen_key varchar(80)  not null,
    name       varchar(150) not null,
    payload    text         not null,
    created_at timestamptz  not null default now()
);
create index ix_saved_filters on saved_filters (user_id, company_id, screen_key);

-- ---------- Tiền tệ ----------
create table currencies (
    code     char(3) primary key,
    name     varchar(80) not null,
    decimals smallint    not null default 2
);

create table exchange_rates (
    id        serial primary key,
    currency  char(3)       not null references currencies(code),
    rate_date date          not null,
    rate      numeric(18,4) not null check (rate > 0),
    unique (currency, rate_date)
);

-- ---------- Hệ thống tài khoản ----------
-- Mẫu hệ thống tài khoản dùng để sinh cho từng đơn vị mới.
create table account_templates (
    template      varchar(20)  not null,
    code          varchar(20)  not null,
    name          varchar(250) not null,
    parent_code   varchar(20),
    nature        char(1)      not null default 'B',
    track_partner boolean      not null default false,
    primary key (template, code)
);

create table accounts (
    id            serial primary key,
    company_id    int          not null references companies(id) on delete cascade,
    code          varchar(20)  not null,
    name          varchar(250) not null,
    name_en       varchar(250),
    parent_code   varchar(20),
    level         smallint     not null default 1,
    nature        char(1)      not null default 'B' check (nature in ('D','C','B')), -- D dư Nợ, C dư Có, B lưỡng tính
    track_partner boolean      not null default false,   -- bắt buộc chọn đối tượng khi hạch toán
    is_active     boolean      not null default true,
    unique (company_id, code)
);

-- ---------- Danh mục đối tượng ----------
create table partner_groups (
    id         serial primary key,
    company_id int          not null references companies(id) on delete cascade,
    code       varchar(30)  not null,
    name       varchar(200) not null,
    unique (company_id, code)
);

create table partners (
    id                 serial primary key,
    company_id         int          not null references companies(id) on delete cascade,
    code               varchar(30)  not null,
    name               varchar(250) not null,
    tax_code           varchar(20),
    address            text,
    phone              varchar(50),
    email              varchar(150),
    contact_person     varchar(150),
    is_customer        boolean      not null default false,
    is_supplier        boolean      not null default false,
    is_employee        boolean      not null default false,
    group_id           int references partner_groups(id) on delete set null,
    bank_account_no    varchar(40),
    bank_name          varchar(200),
    payment_terms_days int,
    credit_limit       numeric(18,2),
    note               text,
    is_active          boolean      not null default true,
    unique (company_id, code)
);

create table bank_accounts (
    id         serial primary key,
    company_id int          not null references companies(id) on delete cascade,
    code       varchar(30)  not null,
    account_no varchar(40)  not null,
    bank_name  varchar(200) not null,
    branch     varchar(200),
    gl_account varchar(20)  not null,
    currency   char(3)      not null default 'VND' references currencies(code),
    is_active  boolean      not null default true,
    unique (company_id, code)
);

-- Vụ việc / hợp đồng / công trình dùng để theo dõi chi tiết.
create table jobs (
    id         serial primary key,
    company_id int          not null references companies(id) on delete cascade,
    code       varchar(30)  not null,
    name       varchar(250) not null,
    start_date date,
    end_date   date,
    is_active  boolean      not null default true,
    unique (company_id, code)
);

-- ---------- Kỳ kế toán ----------
create table fiscal_periods (
    company_id int     not null references companies(id) on delete cascade,
    year       int     not null,
    month      int     not null check (month between 1 and 12),
    is_locked  boolean not null default false,
    locked_by  int,
    locked_at  timestamptz,
    primary key (company_id, year, month)
);

-- ---------- Chứng từ ----------
create table voucher_sequences (
    company_id   int        not null references companies(id) on delete cascade,
    voucher_type varchar(4) not null,
    period       char(4)    not null,  -- yyMM
    last_no      int        not null,
    primary key (company_id, voucher_type, period)
);

create table vouchers (
    id                bigserial primary key,
    company_id        int           not null references companies(id) on delete cascade,
    voucher_type      varchar(4)    not null,
    voucher_no        varchar(30)   not null,
    voucher_date      date          not null,
    posting_date      date          not null,
    partner_id        int references partners(id),
    partner_name      varchar(250),
    partner_address   text,
    contact_person    varchar(150),               -- người nộp / người nhận tiền
    description       text,
    currency          char(3)       not null default 'VND' references currencies(code),
    exchange_rate     numeric(18,4) not null default 1,
    bank_account_id   int references bank_accounts(id),
    header_account    varchar(20),                -- TK tiền của phiếu thu/chi/báo nợ/báo có
    total_amount      numeric(18,2) not null default 0,
    total_amount_vnd  numeric(18,2) not null default 0,
    attachments_count int           not null default 0,
    status            varchar(10)   not null default 'draft' check (status in ('draft','posted')),
    created_by        int,
    created_at        timestamptz   not null default now(),
    updated_by        int,
    updated_at        timestamptz,
    posted_by         int,
    posted_at         timestamptz,
    unique (company_id, voucher_type, voucher_no)
);
create index ix_vouchers_date on vouchers (company_id, voucher_type, voucher_date);

create table voucher_lines (
    id             bigserial primary key,
    voucher_id     bigint        not null references vouchers(id) on delete cascade,
    line_no        int           not null,
    debit_account  varchar(20)   not null,
    credit_account varchar(20)   not null,
    amount         numeric(18,2) not null,   -- nguyên tệ
    amount_vnd     numeric(18,2) not null,   -- quy đổi
    description    text,
    partner_id     int references partners(id),
    job_id         int references jobs(id)
);
create index ix_voucher_lines_voucher on voucher_lines (voucher_id);

-- Sổ cái: mỗi dòng chứng từ đã ghi sổ sinh 2 dòng (bên Nợ và bên Có).
create table ledger_entries (
    id             bigserial primary key,
    company_id     int           not null references companies(id) on delete cascade,
    voucher_id     bigint        not null references vouchers(id) on delete cascade,
    line_id        bigint        not null,
    voucher_type   varchar(4)    not null,
    voucher_no     varchar(30)   not null,
    voucher_date   date          not null,
    posting_date   date          not null,
    account        varchar(20)   not null,
    contra_account varchar(20)   not null,
    debit          numeric(18,2) not null default 0,
    credit         numeric(18,2) not null default 0,
    debit_fc       numeric(18,2) not null default 0,
    credit_fc      numeric(18,2) not null default 0,
    currency       char(3)       not null,
    partner_id     int,
    job_id         int,
    description    text
);
create index ix_ledger_account_date on ledger_entries (company_id, account, posting_date);
create index ix_ledger_partner      on ledger_entries (company_id, partner_id, account);
create index ix_ledger_voucher      on ledger_entries (voucher_id);

-- Số dư đầu kỳ tại ngày bắt đầu dùng phần mềm (companies.start_date).
create table opening_balances (
    id         serial primary key,
    company_id int           not null references companies(id) on delete cascade,
    account    varchar(20)   not null,
    partner_id int references partners(id),
    debit      numeric(18,2) not null default 0,
    credit     numeric(18,2) not null default 0,
    debit_fc   numeric(18,2) not null default 0,
    credit_fc  numeric(18,2) not null default 0,
    currency   char(3)       not null default 'VND'
);
create unique index ux_opening_balances on opening_balances (company_id, account, coalesce(partner_id, 0));

-- ---------- Dữ liệu chuẩn ----------
insert into currencies (code, name, decimals) values
 ('VND', 'Việt Nam đồng', 0),
 ('USD', 'Đô la Mỹ', 2),
 ('EUR', 'Euro', 2),
 ('JPY', 'Yên Nhật', 0),
 ('CNY', 'Nhân dân tệ', 2),
 ('KRW', 'Won Hàn Quốc', 0);

insert into roles (code, name, permissions, is_system) values
 ('ADMIN',   'Quản trị hệ thống', array['sys.admin','cat.view','cat.edit','voucher.view','voucher.edit','voucher.post','report.view','period.lock'], true),
 ('KETOAN',  'Kế toán viên',      array['cat.view','cat.edit','voucher.view','voucher.edit','voucher.post','report.view'], true),
 ('KTT',     'Kế toán trưởng',    array['cat.view','cat.edit','voucher.view','voucher.edit','voucher.post','report.view','period.lock'], true),
 ('XEM',     'Chỉ xem',           array['cat.view','voucher.view','report.view'], true);
