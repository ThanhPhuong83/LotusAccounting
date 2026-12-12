-- 162: công đoạn sản xuất, trung tâm công việc, năng lực máy.
-- Trung tâm công việc: năng lực một ngày làm việc = số máy / người × giờ mỗi ca × số ca × hiệu suất %, theo ngày làm việc trong tuần + ngày nghỉ lễ của
-- đơn vị (company_settings.holidays) + ngày ngoại lệ (đổi giờ năng lực / nghỉ); TSCĐ (máy) gắn trung tâm: giờ dừng máy của lệnh bảo trì (160) trừ năng lực.
-- Đơn giá giờ (nhân công / máy / sản xuất chung) để gợi ý giá thành định mức (134) từ quy trình công nghệ.
-- Quy trình công nghệ của mặt hàng: các công đoạn theo thứ tự (trung tâm, giờ chuẩn bị / lô, giờ máy / sản phẩm, số người, số máy dùng đồng thời, ngày chờ
-- trước / chuyển sau). Lập lệnh sản xuất chụp quy trình vào công đoạn của lệnh và lập lịch lùi từ ngày phải xong (năng lực vô hạn); dời ngày tay được.
-- Báo cáo công đoạn: SL đạt / hỏng, giờ máy, giờ công thực tế, tổ / người làm; công đoạn sau không vượt SL đạt của công đoạn trước; báo công đoạn cuối tự lập
-- báo hoàn thành lệnh (production_completions). Giờ thực tế trong tháng theo vụ việc của lệnh là căn cứ phân bổ chi phí chung khi tính giá thành.

alter table company_settings add column if not exists capacity_horizon_days int not null default 14 check (capacity_horizon_days between 1 and 366);

create table if not exists work_centers (
    id              serial primary key,
    company_id      int           not null references companies(id) on delete cascade,
    code            varchar(30)   not null,
    name            varchar(200)  not null,
    units           int           not null default 1 check (units between 1 and 10000),            -- số máy / người
    hours_per_shift numeric(6,2)  not null default 8 check (hours_per_shift > 0 and hours_per_shift <= 24),
    shifts          int           not null default 1 check (shifts between 1 and 4),
    efficiency      numeric(6,2)  not null default 100 check (efficiency > 0 and efficiency <= 300),  -- %
    work_days       varchar(7)    not null default '1111100' check (work_days ~ '^[01]{7}$'),         -- thứ 2 → chủ nhật
    queue_days      int           not null default 0 check (queue_days between 0 and 365),            -- ngày chờ trước công đoạn
    labor_rate      numeric(18,2) not null default 0 check (labor_rate >= 0),                         -- đơn giá giờ công
    machine_rate    numeric(18,2) not null default 0 check (machine_rate >= 0),                       -- đơn giá giờ máy
    overhead_rate   numeric(18,2) not null default 0 check (overhead_rate >= 0),                      -- sản xuất chung / giờ máy
    note            varchar(500),
    is_active       boolean       not null default true,
    created_at      timestamptz   not null default now(),
    unique (company_id, code),
    check (hours_per_shift * shifts <= 24)
);

create table if not exists work_center_assets (
    work_center_id  int not null references work_centers(id) on delete cascade,
    asset_id        int not null references fixed_assets(id),
    primary key (work_center_id, asset_id)
);
create unique index if not exists ux_work_center_assets_asset on work_center_assets(asset_id);

create table if not exists work_center_exceptions (
    id              serial primary key,
    work_center_id  int           not null references work_centers(id) on delete cascade,
    day             date          not null,
    hours           numeric(8,2)  not null check (hours >= 0),   -- tổng giờ năng lực ngày đó (0 = nghỉ), đã gồm hiệu suất
    note            varchar(300),
    unique (work_center_id, day)
);

create table if not exists routing_operations (
    id              serial primary key,
    company_id      int           not null references companies(id) on delete cascade,
    item_id         int           not null references items(id) on delete cascade,
    seq             int           not null check (seq > 0),
    name            varchar(200)  not null,
    work_center_id  int           not null references work_centers(id),
    setup_hours     numeric(10,3) not null default 0 check (setup_hours >= 0),     -- giờ chuẩn bị mỗi lệnh
    run_hours       numeric(12,5) not null default 0 check (run_hours >= 0),       -- giờ máy / 1 sản phẩm
    crew            numeric(6,2)  not null default 1 check (crew >= 0),            -- số người đứng máy (giờ công = giờ máy × số người)
    machines        int           not null default 1 check (machines >= 1),        -- số máy dùng đồng thời
    move_days       int           not null default 0 check (move_days between 0 and 365),
    note            varchar(500),
    unique (item_id, seq)
);
create index if not exists ix_routing_operations_company on routing_operations(company_id, item_id);

create table if not exists production_order_operations (
    id              serial primary key,
    order_id        int           not null references production_orders(id) on delete cascade,
    line_id         int           not null references production_order_lines(id) on delete cascade,
    seq             int           not null check (seq > 0),
    name            varchar(200)  not null,
    work_center_id  int           not null references work_centers(id),
    setup_hours     numeric(10,3) not null default 0 check (setup_hours >= 0),
    run_hours       numeric(12,5) not null default 0 check (run_hours >= 0),
    crew            numeric(6,2)  not null default 1 check (crew >= 0),
    machines        int           not null default 1 check (machines >= 1),
    move_days       int           not null default 0 check (move_days between 0 and 365),
    start_date      date,
    end_date        date,
    manual_dates    boolean       not null default false,   -- người dùng dời ngày: lập lại lịch tự động bỏ qua
    late            boolean       not null default false,   -- lập lịch lùi không kịp (bắt đầu trước ngày lệnh) → lập tiến từ ngày lệnh
    closed          boolean       not null default false,   -- kết thúc công đoạn dù chưa đủ SL
    note            varchar(500),
    unique (line_id, seq),
    check (end_date is null or start_date is not null and end_date >= start_date)
);
create index if not exists ix_production_order_operations_order on production_order_operations(order_id);
create index if not exists ix_production_order_operations_wc on production_order_operations(work_center_id, start_date);

create table if not exists production_operation_reports (
    id              serial primary key,
    order_id        int           not null references production_orders(id) on delete cascade,
    operation_id    int           not null references production_order_operations(id) on delete cascade,
    report_date     date          not null,
    good_qty        numeric(18,3) not null default 0 check (good_qty >= 0),
    scrap_qty       numeric(18,3) not null default 0 check (scrap_qty >= 0),
    machine_hours   numeric(12,3) not null default 0 check (machine_hours >= 0),
    labor_hours     numeric(12,3) not null default 0 check (labor_hours >= 0),
    worker          varchar(200),
    note            varchar(300),
    completion_id   int           references production_completions(id),   -- công đoạn cuối: lần báo hoàn thành do báo cáo lập
    created_by      int,
    created_at      timestamptz   not null default now(),
    check (good_qty + scrap_qty > 0 or machine_hours + labor_hours > 0)
);
create index if not exists ix_production_operation_reports_op on production_operation_reports(operation_id);
create index if not exists ix_production_operation_reports_order on production_operation_reports(order_id, report_date);
