-- =====================================================================
-- 147_mrp: hoạch định nhu cầu vật tư (MRP).
--   Thông số hoạch định trên mặt hàng: thời gian mua / sản xuất (ngày), SL đặt tối thiểu, bội số đặt, cách cung ứng
--   (auto = có định mức NVL thì sản xuất, không thì mua; buy; make). Tồn an toàn dùng lại tồn tối thiểu (min_stock).
--   mrp_forecasts: nhu cầu dự kiến (dự báo bán / kế hoạch sản xuất) theo mặt hàng × ngày cần.
--   mrp_runs: mỗi lần chạy MRP (tham số + kết quả từng mặt hàng dạng JSON); mrp_planned_orders: lệnh dự kiến (mua / sản xuất) của lần chạy,
--   chuyển thành đơn mua hàng / đề nghị mua (orders) hoặc lệnh sản xuất — xoá đơn / lệnh thì lệnh dự kiến trở lại chưa chuyển.
-- =====================================================================

alter table items add column if not exists lead_time_days int not null default 0;
alter table items add column if not exists min_order_qty numeric(18,3) not null default 0;
alter table items add column if not exists order_multiple numeric(18,3) not null default 0;
alter table items add column if not exists supply_type varchar(4) not null default 'auto';
alter table items add constraint items_mrp_check check (
    lead_time_days between 0 and 365 and min_order_qty >= 0 and order_multiple >= 0 and supply_type in ('auto', 'buy', 'make'));

create table if not exists mrp_forecasts (
    id          serial primary key,
    company_id  int           not null references companies(id) on delete cascade,
    item_id     int           not null references items(id) on delete cascade,
    need_date   date          not null,
    quantity    numeric(18,3) not null check (quantity > 0),
    note        varchar(300),
    created_at  timestamptz   not null default now()
);
create index if not exists ix_mrp_forecasts_company on mrp_forecasts (company_id, need_date);

create table if not exists mrp_runs (
    id          serial primary key,
    company_id  int           not null references companies(id) on delete cascade,
    run_date    date          not null,
    end_date    date          not null,
    bucket      varchar(5)    not null check (bucket in ('day', 'week', 'month')),
    options     jsonb         not null,
    result      jsonb         not null,
    note        varchar(300),
    created_by  int,
    created_at  timestamptz   not null default now(),
    check (end_date >= run_date)
);
create index if not exists ix_mrp_runs_company on mrp_runs (company_id, created_at desc);

create table if not exists mrp_planned_orders (
    id                  serial primary key,
    run_id              int           not null references mrp_runs(id) on delete cascade,
    seq                 int           not null,
    item_id             int           not null references items(id) on delete cascade,
    make                boolean       not null,
    quantity            numeric(18,3) not null check (quantity > 0),
    release_date        date          not null,
    need_date           date          not null,
    late                boolean       not null default false,
    supplier_id         int           references partners(id) on delete set null,
    unit_price          numeric(18,2),
    order_id            int           references orders(id) on delete set null,
    production_order_id int           references production_orders(id) on delete set null,
    converted_by        int,
    converted_at        timestamptz,
    unique (run_id, seq),
    check (need_date >= release_date)
);
create index if not exists ix_mrp_planned_run on mrp_planned_orders (run_id);
create index if not exists ix_mrp_planned_order on mrp_planned_orders (order_id) where order_id is not null;
create index if not exists ix_mrp_planned_production on mrp_planned_orders (production_order_id) where production_order_id is not null;
