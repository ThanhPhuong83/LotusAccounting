-- =====================================================================
-- 060_resource_tax: thuế tài nguyên — TK 3336 + tờ khai theo tháng (mẫu 01/TAIN, bản nháp): từng loại tài nguyên khai thác (sản lượng × giá tính thuế
-- đơn vị × thuế suất); lưu tờ khai lập phiếu kế toán Nợ TK chi phí (mặc định 6278) / Có 3336, ghi sổ ngay.
-- =====================================================================

insert into account_templates (template, code, name, parent_code, nature, track_partner)
select 'VN', '3336', 'Thuế tài nguyên', '333', 'B', false
where exists (select 1 from account_templates where template = 'VN' and code = '333')
  and not exists (select 1 from account_templates where template = 'VN' and code = '3336');

insert into accounts (company_id, code, name, parent_code, level, nature, track_partner)
select a.company_id, '3336', 'Thuế tài nguyên', '333', a.level + 1, 'B', false
from accounts a
where a.code = '333'
  and not exists (select 1 from accounts c where c.company_id = a.company_id and c.code = '3336');

create table resource_tax_returns (
    id           serial primary key,
    company_id   int          not null references companies(id) on delete cascade,
    period_start date         not null,                                   -- ngày 01 của tháng kê khai
    description  text,
    voucher_id   bigint references vouchers(id) on delete set null,       -- phiếu kế toán Nợ chi phí / Có 3336
    created_by   int,
    created_at   timestamptz  not null default now(),
    updated_at   timestamptz  not null default now(),
    unique (company_id, period_start)
);

create table resource_tax_lines (
    id         serial primary key,
    return_id  int           not null references resource_tax_returns(id) on delete cascade,
    line_no    int           not null,
    resource   varchar(200)  not null,                 -- loại tài nguyên (đất, đá, cát, nước thiên nhiên, khoáng sản…)
    unit       varchar(30)   not null,
    quantity   numeric(18,3) not null,                 -- sản lượng tài nguyên khai thác chịu thuế
    price      numeric(18,2) not null,                 -- giá tính thuế đơn vị (theo bảng giá của UBND tỉnh)
    rate       numeric(6,2)  not null,                 -- thuế suất (%)
    tax        numeric(18,2) not null,
    account    varchar(20)   not null,                 -- TK chi phí (Nợ)
    job_id     int references jobs(id)
);
create index ix_resource_tax_lines_return on resource_tax_lines (return_id);
