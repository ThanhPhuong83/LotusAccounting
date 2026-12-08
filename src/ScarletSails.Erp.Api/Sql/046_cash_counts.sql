-- Kiểm kê quỹ tiền mặt (mẫu 08a-TT): số dư sổ quỹ tại thời điểm kiểm kê, số đếm theo mệnh giá, thành phần ban kiểm kê, phiếu xử lý chênh lệch.
create table cash_counts (
    id             serial primary key,
    company_id     int            not null references companies(id) on delete cascade,
    count_no       varchar(30)    not null,
    count_date     date           not null,
    count_time     varchar(10),
    account        varchar(20)    not null default '1111',
    book_balance   numeric(18,2)  not null default 0,
    counted_amount numeric(18,2)  not null default 0,
    members        jsonb          not null default '[]',   -- [{name, position, represent}]
    denominations  jsonb          not null default '[]',   -- [{value, count}]
    reason         text,
    conclusion     text,
    voucher_id     bigint references vouchers(id) on delete set null,
    created_by     int,
    created_at     timestamptz    not null default now(),
    unique (company_id, count_no)
);
create index cash_counts_company_idx on cash_counts(company_id, count_date);
