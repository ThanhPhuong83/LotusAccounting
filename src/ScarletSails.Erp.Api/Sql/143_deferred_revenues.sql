-- =====================================================================
-- 143_deferred_revenues: doanh thu chưa thực hiện (TK 3387) phân bổ nhiều kỳ.
--   deferred_revenues: một khoản nhận trước (cho thuê, dịch vụ trả trước nhiều kỳ, lãi nhận trước…) — tổng tiền, số tháng, tháng bắt đầu, TK 3387 / TK doanh thu,
--     khách hàng, chứng từ ghi Có 3387 gốc, số đã phân bổ trước khi dùng phần mềm.
--   deferred_revenue_lines: số đã phân bổ theo tháng — thuộc chứng từ cuối kỳ DT (Nợ 3387 / Có 511x); xoá chứng từ (huỷ / chạy lại) xoá theo.
--   Số phân bổ tháng = luỹ kế theo lịch (tổng × số tháng đã qua / số tháng, tháng cuối nhận phần còn lại) − đã phân bổ trước đó (bù tháng bị bỏ sót).
-- =====================================================================

create table if not exists deferred_revenues (
    id                serial primary key,
    company_id        int           not null references companies(id) on delete cascade,
    code              varchar(30)   not null,
    name              text          not null,
    partner_id        int references partners(id),
    source_voucher_id bigint references vouchers(id) on delete set null,
    start_month       date          not null check (extract(day from start_month) = 1),
    months            int           not null check (months between 1 and 600),
    amount            numeric(18,2) not null check (amount > 0),
    allocated_before  numeric(18,2) not null default 0 check (allocated_before >= 0),
    deferred_account  varchar(20)   not null default '3387',
    revenue_account   varchar(20)   not null,
    job_id            int references jobs(id),
    description       text,
    is_active         boolean       not null default true,
    created_by        int,
    created_at        timestamptz   not null default now(),
    updated_by        int,
    updated_at        timestamptz,
    unique (company_id, code),
    check (allocated_before <= amount)
);

create table if not exists deferred_revenue_lines (
    id          bigserial primary key,
    company_id  int           not null references companies(id) on delete cascade,
    deferred_id int           not null references deferred_revenues(id),
    year        int           not null,
    month       int           not null check (month between 1 and 12),
    amount      numeric(18,2) not null,
    voucher_id  bigint        not null references vouchers(id) on delete cascade,
    unique (deferred_id, year, month)
);
create index if not exists ix_deferred_revenue_lines_company on deferred_revenue_lines (company_id, year, month);
