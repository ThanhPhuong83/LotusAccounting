-- =====================================================================
-- 021_hr_costs: chi phí nhân sự khác do HRM gửi theo tháng (nhà ăn, lao động thuê ngoài, xe đưa đón).
-- Mỗi tháng × loại một chứng từ hệ thống NS: Nợ TK chi phí của loại / Có TK phải trả (331) theo nhà cung cấp.
-- Gửi lại cùng tháng × loại = thay chứng từ cũ. HRM gửi qua POST /api/integrations/hr-costs (khoá API phạm vi payroll).
-- =====================================================================

create table hr_cost_mappings (
    id                serial primary key,
    company_id        int          not null references companies(id) on delete cascade,
    category          varchar(20)  not null check (category in ('canteen', 'outsourcing', 'transport')),
    expense_account   varchar(20)  not null,
    payable_account   varchar(20)  not null default '331',
    job_id            int references jobs(id),
    partner_id        int references partners(id) on delete set null,   -- nhà cung cấp mặc định khi không khớp được
    unique (company_id, category)
);

create table hr_cost_batches (
    id          serial primary key,
    company_id  int           not null references companies(id) on delete cascade,
    year        int           not null,
    month       int           not null check (month between 1 and 12),
    category    varchar(20)   not null check (category in ('canteen', 'outsourcing', 'transport')),
    source      varchar(10)   not null check (source in ('api', 'manual')),
    voucher_id  bigint references vouchers(id) on delete set null,
    total       numeric(18,2) not null default 0,
    created_by  int,
    created_at  timestamptz   not null default now(),
    unique (company_id, year, month, category)
);

create table hr_cost_batch_lines (
    id          serial primary key,
    batch_id    int           not null references hr_cost_batches(id) on delete cascade,
    supplier    varchar(250)  not null,
    tax_code    varchar(20),
    partner_id  int references partners(id) on delete set null,
    quantity    numeric(18,2),
    amount      numeric(18,2) not null,
    description varchar(250)
);
