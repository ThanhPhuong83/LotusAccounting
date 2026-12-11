-- 127: danh sách nhà cung cấp có rủi ro về thuế (doanh nghiệp rủi ro cao, bỏ địa chỉ kinh doanh, ngừng hoạt động, ngừng sử dụng hoá đơn… theo thông báo
-- của cơ quan thuế) — cảnh báo khi lập chứng từ mua, báo cáo hoá đơn mua vào của các NCC này. Gỡ khỏi danh sách: is_active = false (giữ lịch sử).
create table if not exists risky_taxpayers (
    id             serial primary key,
    company_id     int          not null references companies(id) on delete cascade,
    tax_code       varchar(20)  not null,
    name           varchar(300),
    risk_kind      varchar(20)  not null default 'high_risk'
                   check (risk_kind in ('high_risk', 'abandoned', 'closed', 'invoice_stopped', 'other')),
    effective_date date,
    source         varchar(200),
    note           text,
    is_active      boolean      not null default true,
    removed_date   date,
    created_at     timestamptz  not null default now(),
    unique (company_id, tax_code)
);

-- MST trong danh sách khớp MST trên hoá đơn: trùng hẳn, hoặc danh sách ghi MST 10 số thì khớp cả đơn vị phụ thuộc (10 số-3 số).
create or replace function erp_tax_match(entry text, code text) returns boolean
language sql immutable as $$
    select entry is not null and code is not null
       and (entry = regexp_replace(code, '[\s.]', '', 'g')
            or (length(entry) = 10 and split_part(regexp_replace(code, '[\s.]', '', 'g'), '-', 1) = entry))
$$;
