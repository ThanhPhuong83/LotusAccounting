-- =====================================================================
-- 269_finite_schedule: xếp lịch công đoạn theo giờ máy còn trống.
--   production_orders.priority: 1 gấp, 2 cao, 3 thường, 4 thấp. company_settings.schedule_order: thứ tự xếp lệnh (ưu tiên, ngày phải xong, ngày lệnh).
--   routing_operation_alternatives: trung tâm làm thay khai trên quy trình, giờ máy riêng; production_operation_alternatives: chụp vào công đoạn của lệnh.
--   production_operation_days: giờ từng ngày của công đoạn đã xếp. Không có dòng nào thì giờ rải theo năng lực từ ngày bắt đầu đến ngày kết thúc như trước.
-- =====================================================================

alter table production_orders add column priority smallint not null default 3 check (priority between 1 and 4);

alter table company_settings add column schedule_order varchar(20) not null default 'priority,due,order'
    check (schedule_order in ('priority,due,order', 'priority,order,due', 'due,priority,order', 'due,order,priority', 'order,priority,due', 'order,due,priority'));

create table routing_operation_alternatives (
    routing_operation_id int           not null references routing_operations(id) on delete cascade,
    work_center_id       int           not null references work_centers(id),
    setup_hours          numeric(10,3) not null default 0 check (setup_hours >= 0),
    run_hours            numeric(12,5) not null default 0 check (run_hours >= 0),
    crew                 numeric(6,2)  not null default 1 check (crew >= 0),
    machines             int           not null default 1 check (machines >= 1),
    primary key (routing_operation_id, work_center_id)
);
create index ix_routing_operation_alternatives_wc on routing_operation_alternatives (work_center_id);

create table production_operation_alternatives (
    operation_id   int           not null references production_order_operations(id) on delete cascade,
    work_center_id int           not null references work_centers(id),
    setup_hours    numeric(10,3) not null default 0 check (setup_hours >= 0),
    run_hours      numeric(12,5) not null default 0 check (run_hours >= 0),
    crew           numeric(6,2)  not null default 1 check (crew >= 0),
    machines       int           not null default 1 check (machines >= 1),
    primary key (operation_id, work_center_id)
);
create index ix_production_operation_alternatives_wc on production_operation_alternatives (work_center_id);

create table production_operation_days (
    operation_id int           not null references production_order_operations(id) on delete cascade,
    day          date          not null,
    hours        numeric(10,3) not null check (hours > 0),
    primary key (operation_id, day)
);
