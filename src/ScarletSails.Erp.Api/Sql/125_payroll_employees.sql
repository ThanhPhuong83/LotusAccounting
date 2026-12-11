-- 125: chi tiết lương theo nhân viên (tuỳ chọn, kèm bảng theo bộ phận từ HRM / Excel) — bảng thanh toán tiền lương, tổng hợp lương nhân viên,
-- khấu trừ thuế TNCN (số liệu tờ khai, chứng từ khấu trừ). Hạch toán vẫn theo bảng bộ phận (cộng từ chi tiết khi có).
create table if not exists payroll_employee_lines (
    id               bigserial primary key,
    batch_id         int           not null references payroll_batches(id) on delete cascade,
    employee_code    varchar(50)   not null,
    employee_name    varchar(200)  not null,
    tax_code         varchar(20),
    id_card_no       varchar(20),
    department       varchar(150)  not null,
    residency        varchar(12)   not null default 'contract' check (residency in ('contract', 'casual', 'nonresident')),
    work_days        numeric(6,2),
    base_salary      numeric(18,2) not null default 0,
    gross            numeric(18,2) not null default 0,   -- tổng thu nhập
    taxable          numeric(18,2) not null default 0,   -- thu nhập chịu thuế
    emp_si           numeric(18,2) not null default 0,
    emp_hi           numeric(18,2) not null default 0,
    emp_ui           numeric(18,2) not null default 0,
    emp_union        numeric(18,2) not null default 0,
    dependents       int           not null default 0,
    family_deduction numeric(18,2) not null default 0,   -- giảm trừ gia cảnh (bản thân + người phụ thuộc)
    assessable       numeric(18,2) not null default 0,   -- thu nhập tính thuế
    pit              numeric(18,2) not null default 0,
    other_deduct     numeric(18,2) not null default 0,
    net              numeric(18,2) not null default 0,
    co_si            numeric(18,2) not null default 0,
    co_hi            numeric(18,2) not null default 0,
    co_ui            numeric(18,2) not null default 0,
    co_union         numeric(18,2) not null default 0,
    unique (batch_id, employee_code)
);
create index if not exists ix_payroll_employee_lines_code on payroll_employee_lines (employee_code);
