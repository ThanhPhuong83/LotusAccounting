-- Lịch trả nợ theo ngân hàng (nhập tay / dán từ Excel): cách trả nợ "custom" dùng các dòng này thay cho công thức.
alter table loan_contracts drop constraint if exists loan_contracts_repayment_method_check;
alter table loan_contracts add constraint loan_contracts_repayment_method_check
    check (repayment_method in ('none', 'bullet', 'equal_principal', 'annuity', 'custom'));

create table loan_schedule_rows (
    loan_id   int           not null references loan_contracts(id) on delete cascade,
    seq       int           not null check (seq between 1 and 600),
    due_date  date          not null,
    principal numeric(18,2) not null default 0 check (principal >= 0),
    interest  numeric(18,2) not null default 0 check (interest >= 0),
    note      varchar(200),
    primary key (loan_id, seq)
);
