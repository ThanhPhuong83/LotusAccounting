-- 128: chi phí sản xuất kinh doanh dở dang đầu kỳ (số dư TK 154 tại ngày bắt đầu dùng phần mềm) chi tiết theo đối tượng tập hợp chi phí
-- (vụ việc / công trình / hợp đồng / đơn hàng; trống = không theo đối tượng) và khoản mục (621, 622, 623, 627).
-- Có khai báo thì tính giá thành dùng số này thay cho số dư đầu kỳ TK 154 (tổng phải khớp — màn đối chiếu báo lệch), lần tính đầu tiên chia
-- dở dang đầu kỳ theo khoản mục đã khai thay vì dồn vào 621; báo cáo tiến độ, kết chuyển giá vốn dự án cộng phần dở dang đầu kỳ của dự án.
create table if not exists wip_openings (
    id         serial primary key,
    company_id int           not null references companies(id) on delete cascade,
    job_id     int           references jobs(id) on delete cascade,
    account    varchar(20)   not null default '154',
    material   numeric(18,2) not null default 0 check (material >= 0),
    labor      numeric(18,2) not null default 0 check (labor >= 0),
    machine    numeric(18,2) not null default 0 check (machine >= 0),
    overhead   numeric(18,2) not null default 0 check (overhead >= 0),
    note       varchar(500)
);
create unique index if not exists ux_wip_openings on wip_openings (company_id, coalesce(job_id, 0), account);
