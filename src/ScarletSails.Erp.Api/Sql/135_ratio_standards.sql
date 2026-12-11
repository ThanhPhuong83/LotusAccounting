-- 135: tiêu chuẩn chỉ số phân tích tài chính do đơn vị tự đặt (cận dưới / cận trên); không có dòng = dùng tiêu chuẩn mặc định của phần mềm.
create table if not exists ratio_standards (
    company_id int           not null references companies(id) on delete cascade,
    code       varchar(40)   not null,
    min_value  numeric(18,4),
    max_value  numeric(18,4),
    updated_by int,
    updated_at timestamptz   not null default now(),
    primary key (company_id, code),
    check (min_value is null or max_value is null or min_value <= max_value)
);
