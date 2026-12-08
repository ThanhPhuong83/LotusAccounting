-- =====================================================================
-- 025_cash_requests_loans: đề nghị thu / chi tiền (duyệt rồi lập phiếu) và khế ước vay (theo dõi dư nợ gốc, lãi theo từng khế ước).
-- Khế ước gắn vào dòng hạch toán (voucher_lines.loan_id → ledger_entries.loan_id) ở TK vay 341x, lãi vay 635, lãi phải trả 335.
-- =====================================================================

create table loan_contracts (
    id              serial primary key,
    company_id      int           not null references companies(id) on delete cascade,
    code            varchar(30)   not null,
    contract_no     varchar(80),
    lender_id       int references partners(id) on delete set null,
    account         varchar(20)   not null default '3411',
    currency        char(3)       not null default 'VND' references currencies(code),
    amount          numeric(18,2) not null default 0 check (amount >= 0),   -- hạn mức / số tiền vay theo hợp đồng
    interest_rate   numeric(8,4)  not null default 0 check (interest_rate >= 0),   -- %/năm
    start_date      date,
    end_date        date,
    opening_balance numeric(18,2) not null default 0 check (opening_balance >= 0), -- dư nợ gốc tại ngày bắt đầu dùng phần mềm
    note            varchar(500),
    is_active       boolean       not null default true,
    unique (company_id, code)
);

alter table voucher_lines add column loan_id int references loan_contracts(id);   -- khế ước đã dùng thì không xoá được
alter table ledger_entries add column loan_id int references loan_contracts(id);
create index ix_ledger_loan on ledger_entries (loan_id) where loan_id is not null;

create table cash_requests (
    id            serial primary key,
    company_id    int           not null references companies(id) on delete cascade,
    kind          varchar(10)   not null check (kind in ('receipt', 'payment')),
    request_no    varchar(30)   not null,
    request_date  date          not null,
    due_date      date,
    partner_id    int references partners(id) on delete set null,
    requester     varchar(150),
    account       varchar(20)   not null,              -- TK đối ứng đề xuất (331, 141, 642…)
    amount        numeric(18,2) not null check (amount > 0),
    reason        varchar(500)  not null,
    status        varchar(10)   not null default 'draft' check (status in ('draft', 'submitted', 'approved', 'rejected', 'done', 'cancelled')),
    decided_by    int,
    decided_at    timestamptz,
    decision_note varchar(500),
    voucher_id    bigint references vouchers(id) on delete set null,
    created_by    int,
    created_at    timestamptz   not null default now(),
    updated_at    timestamptz   not null default now(),
    unique (company_id, request_no)
);
create index ix_cash_requests on cash_requests (company_id, status, request_date);
