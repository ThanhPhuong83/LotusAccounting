-- Tiền lương: thanh toán theo kỳ lương — trả lương (Nợ 3341) và nộp BHXH 3383, BHYT 3384, BHTN 3386, KPCĐ 3382, thuế TNCN 3335.
-- Gắn với kỳ (năm, tháng) thay vì đợt hạch toán để nhận lại bảng lương không làm mất liên kết; xoá phiếu chi thì dòng theo dõi tự xoá.
create table payroll_payments (
    id          bigserial primary key,
    company_id  int            not null references companies(id) on delete cascade,
    year        int            not null,
    month       int            not null check (month between 1 and 12),
    kind        varchar(10)    not null check (kind in ('salary','si','hi','ui','union','pit')),
    voucher_id  bigint         not null references vouchers(id) on delete cascade,
    amount      numeric(18,2)  not null check (amount > 0),
    created_by  int,
    created_at  timestamptz    not null default now()
);
create index payroll_payments_period_idx on payroll_payments(company_id, year, month);
