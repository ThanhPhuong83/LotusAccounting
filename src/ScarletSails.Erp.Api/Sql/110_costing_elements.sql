-- 110: giá thành theo khoản mục (thẻ tính giá thành S37-DN) — mỗi lần tính giá thành lưu theo nhóm giá thành (vụ việc; giản đơn: job_id trống) và khoản mục
-- 621 / 622 / 623 / 627: dở dang đầu kỳ, chi phí phát sinh trong kỳ (621 gồm bán thành phẩm bước trước), dở dang cuối kỳ, giá thành. Dở dang đầu kỳ của
-- lần tính sau lấy tỷ lệ theo dở dang cuối kỳ ở đây. Xoá theo lần tính (huỷ / tính lại tháng).
create table if not exists costing_elements (
    id            serial primary key,
    period_job_id int           not null references period_jobs(id) on delete cascade,
    company_id    int           not null references companies(id) on delete cascade,
    year          int           not null,
    month         int           not null check (month between 1 and 12),
    job_id        int,
    element       varchar(4)    not null check (element in ('621', '622', '623', '627')),
    wip_open      numeric(18,2) not null default 0,
    cost          numeric(18,2) not null default 0,
    transfer_in   numeric(18,2) not null default 0,
    wip_close     numeric(18,2) not null default 0,
    product_cost  numeric(18,2) not null default 0
);
create index if not exists ix_costing_elements_run on costing_elements(period_job_id);
create index if not exists ix_costing_elements_company on costing_elements(company_id, year, month);
