-- =====================================================================
-- 063_mgmt_reports: báo cáo quản trị tự thiết kế — mẫu báo cáo của đơn vị gồm các dòng chỉ tiêu (mã, tên, công thức, cấp, in đậm, kiểu số).
-- Công thức: + − × ÷, [mã dòng], hàm sổ cái PS / PSN / PSC / DK / CK… và hoá đơn bán DSB / GVB / SLB, lọc vụ việc / đối tượng / nhóm / hàng (Domain/MgmtReport).
-- =====================================================================

create table mgmt_reports (
    id          serial primary key,
    company_id  int          not null references companies(id) on delete cascade,
    code        varchar(30)  not null,
    name        varchar(200) not null,
    description text,
    created_by  int,
    created_at  timestamptz  not null default now(),
    updated_at  timestamptz  not null default now(),
    unique (company_id, code)
);

create table mgmt_report_rows (
    report_id int          not null references mgmt_reports(id) on delete cascade,
    line_no   int          not null,
    code      varchar(30),
    name      varchar(300) not null,
    formula   text,
    level     smallint     not null default 0 check (level between 0 and 4),
    bold      boolean      not null default false,
    format    varchar(10)  not null default 'money' check (format in ('money', 'percent', 'number')),
    primary key (report_id, line_no)
);
