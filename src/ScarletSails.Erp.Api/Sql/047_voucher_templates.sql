-- Chứng từ định kỳ: mẫu phiếu thu / chi / báo có / báo nợ / phiếu kế toán lặp lại hàng tháng / quý / năm; mỗi kỳ đã lập (hoặc bỏ qua) ghi một dòng run.
create table voucher_templates (
    id              serial primary key,
    company_id      int           not null references companies(id) on delete cascade,
    name            varchar(200)  not null,
    voucher_type    varchar(4)    not null check (voucher_type in ('PT', 'PC', 'BC', 'BN', 'PK')),
    partner_id      int references partners(id),
    contact_person  varchar(150),
    description     text,
    header_account  varchar(20),
    bank_account_id int references bank_accounts(id),
    frequency       varchar(10)   not null default 'monthly' check (frequency in ('monthly', 'quarterly', 'yearly')),
    day_of_month    int           not null default 0 check (day_of_month between 0 and 31),   -- 0 = ngày cuối tháng
    start_date      date          not null,
    end_date        date,
    auto_post       boolean       not null default true,
    is_active       boolean       not null default true,
    created_by      int,
    created_at      timestamptz   not null default now(),
    check (end_date is null or end_date >= start_date)
);
create index voucher_templates_company_idx on voucher_templates(company_id);

create table voucher_template_lines (
    id             serial primary key,
    template_id    int           not null references voucher_templates(id) on delete cascade,
    line_no        int           not null,
    debit_account  varchar(20),
    credit_account varchar(20),
    amount         numeric(18,2) not null check (amount > 0),
    description    text,
    partner_id     int references partners(id),
    job_id         int references jobs(id)
);
create index voucher_template_lines_tpl_idx on voucher_template_lines(template_id);

-- Kỳ đã lập: xoá chứng từ đã lập thì dòng run mất theo (kỳ đó đến hạn lại); bỏ qua kỳ = run không có chứng từ.
create table voucher_template_runs (
    template_id int          not null references voucher_templates(id) on delete cascade,
    period      varchar(10)  not null,
    run_date    date         not null,
    voucher_id  bigint references vouchers(id) on delete cascade,
    skipped     boolean      not null default false,
    created_at  timestamptz  not null default now(),
    primary key (template_id, period)
);
create index voucher_template_runs_voucher_idx on voucher_template_runs(voucher_id) where voucher_id is not null;
