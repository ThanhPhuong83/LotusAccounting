-- Đối chiếu ngân hàng: sao kê nhập từ Excel, từng dòng khớp với chứng từ trên sổ (tự động / tay) hoặc lập chứng từ mới.
create table bank_statements (
    id              serial primary key,
    company_id      int           not null references companies(id) on delete cascade,
    bank_account_id int           not null references bank_accounts(id) on delete cascade,
    from_date       date          not null,
    to_date         date          not null,
    opening_balance numeric(18,2),
    closing_balance numeric(18,2),
    file_name       varchar(200),
    created_by      int,
    created_at      timestamptz   not null default now(),
    check (to_date >= from_date)
);
create index ix_bank_statements_bank on bank_statements (company_id, bank_account_id, to_date);

create table bank_statement_lines (
    id           bigserial primary key,
    statement_id int           not null references bank_statements(id) on delete cascade,
    line_no      int           not null,
    txn_date     date          not null,
    description  varchar(500),
    reference    varchar(100),
    counterparty varchar(200),
    amount       numeric(18,2) not null check (amount <> 0),   -- + tiền vào tài khoản, − tiền ra
    balance      numeric(18,2),
    voucher_id   bigint references vouchers(id) on delete set null,
    match_kind   varchar(10) check (match_kind in ('auto', 'manual', 'created')),
    unique (statement_id, line_no)
);
create index ix_bank_statement_lines_voucher on bank_statement_lines (voucher_id) where voucher_id is not null;
