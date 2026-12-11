-- 134: giá thành định mức / kế hoạch của một đơn vị sản phẩm theo khoản mục (NVL, nhân công, máy thi công, sản xuất chung), áp dụng từ ngày.
-- Tính giá thành theo tỷ lệ (định mức) tự lấy giá định mức còn hiệu lực cuối tháng khi không nhập; báo cáo so sánh giá thành thực tế với định mức.
create table if not exists standard_costs (
    id             serial primary key,
    company_id     int           not null references companies(id) on delete cascade,
    item_id        int           not null references items(id) on delete cascade,
    effective_from date          not null,
    material       numeric(18,2) not null default 0 check (material >= 0),
    labor          numeric(18,2) not null default 0 check (labor >= 0),
    machine        numeric(18,2) not null default 0 check (machine >= 0),
    overhead       numeric(18,2) not null default 0 check (overhead >= 0),
    note           varchar(500),
    unique (company_id, item_id, effective_from)
);
