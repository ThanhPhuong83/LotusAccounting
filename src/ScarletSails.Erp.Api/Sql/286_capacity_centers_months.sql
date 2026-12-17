-- =====================================================================
-- 286_capacity_centers_months: công suất bình thường theo phân xưởng và từng tháng (VAS 02 đoạn 08; TT 99/2025: chi phí chung cố định không phân bổ ghi 632).
--   * normal_capacities.job_id: phạm vi phân xưởng — vụ việc tập hợp chi phí chung của phân xưởng (TK 627 / 623 ghi vụ việc này), cùng các trung tâm công việc
--     thuộc phân xưởng (normal_capacity_centers) để lấy giờ thực tế từ báo cáo công đoạn. Một dòng: cả đơn vị, một nhà máy hoặc một phân xưởng.
--   * normal_capacity_months: công suất riêng của một tháng (năm, tháng); tháng không khai dùng số chung của dòng.
--   * overhead_fixed_accounts nhận cả TK 623 (chi phí sử dụng máy thi công cố định).
-- =====================================================================
alter table normal_capacities
    add column job_id int references jobs(id) on delete cascade,
    add constraint normal_capacities_scope check (plant_id is null or job_id is null);
drop index ux_normal_capacities;
create unique index ux_normal_capacities on normal_capacities (company_id, coalesce(plant_id, 0), coalesce(job_id, 0));

create table normal_capacity_centers (
    capacity_id    int not null references normal_capacities(id) on delete cascade,
    work_center_id int not null references work_centers(id) on delete cascade,
    primary key (capacity_id, work_center_id)
);

create table normal_capacity_months (
    capacity_id int           not null references normal_capacities(id) on delete cascade,
    year        int           not null check (year between 2000 and 2100),
    month       int           not null check (month between 1 and 12),
    hours       numeric(12,2) not null check (hours > 0),
    primary key (capacity_id, year, month)
);
