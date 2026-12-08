-- =====================================================================
-- 004_period_end: Tài sản (TSCĐ, CCDC), nghiệp vụ cuối kỳ, giá thành (đợt 3).
-- Mỗi nghiệp vụ cuối kỳ sinh MỘT chứng từ hệ thống/tháng (KH, PB, GT, KT, KC) và ghi vào period_jobs;
-- chạy lại = xoá chứng từ cũ rồi lập lại.
-- =====================================================================

-- kind: fixed (TSCĐ: Có TK hao mòn 214x) / tool (CCDC, chi phí trả trước: Có TK 242)
create table fixed_assets (
    id                  serial primary key,
    company_id          int           not null references companies(id) on delete cascade,
    kind                varchar(10)   not null check (kind in ('fixed','tool')),
    code                varchar(40)   not null,
    name                varchar(300)  not null,
    category            varchar(150),
    asset_account       varchar(20)   not null,   -- 211x/213x (TSCĐ) hoặc 242 (CCDC)
    dep_account         varchar(20),              -- 214x (chỉ TSCĐ)
    expense_account     varchar(20)   not null,   -- 6274/6414/6424/6273/6423...
    department          varchar(150),
    job_id              int references jobs(id),
    original_cost       numeric(18,2) not null,
    start_date          date          not null,   -- tháng bắt đầu tính khấu hao/phân bổ
    months              int           not null check (months > 0),
    accumulated_opening numeric(18,2) not null default 0,  -- đã khấu hao/phân bổ trước khi theo dõi trên phần mềm
    disposal_date       date,                     -- ngày ghi giảm: thôi tính từ tháng này
    note                text,
    unique (company_id, kind, code)
);

create table period_jobs (
    id          serial primary key,
    company_id  int          not null references companies(id) on delete cascade,
    job         varchar(20)  not null,
    year        int          not null,
    month       int          not null check (month between 1 and 12),
    voucher_id  bigint references vouchers(id) on delete set null,
    voucher2_id bigint references vouchers(id) on delete set null,   -- giá thành: phiếu nhập kho thành phẩm
    amount      numeric(18,2) not null default 0,
    detail      jsonb,
    run_by      int,
    run_at      timestamptz  not null default now(),
    unique (company_id, job, year, month)
);

create table depreciation_lines (
    id          bigserial primary key,
    company_id  int           not null references companies(id) on delete cascade,
    asset_id    int           not null references fixed_assets(id),
    year        int           not null,
    month       int           not null,
    amount      numeric(18,2) not null,
    voucher_id  bigint        not null references vouchers(id) on delete cascade,
    unique (asset_id, year, month)
);
create index ix_dep_lines_company on depreciation_lines (company_id, year, month);
