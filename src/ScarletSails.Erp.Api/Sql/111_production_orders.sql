-- 111: lệnh sản xuất — thành phẩm cần sản xuất, định mức NVL chụp lại lúc lập lệnh (SL / 1 thành phẩm, gồm hao hụt), báo cáo hoàn thành theo ngày;
-- phiếu xuất kho NVL (XK) / nhập lại NVL thừa (NK ghi Có 621) gắn lệnh. Thành phẩm nhập kho ở bước tính giá thành cuối kỳ: lấy SL hoàn thành trong tháng
-- từ các lệnh (theo vụ việc của lệnh) — lệnh không tự lập phiếu nhập kho thành phẩm.
create table if not exists production_orders (
    id                    serial primary key,
    company_id            int           not null references companies(id) on delete cascade,
    code                  varchar(30)   not null,
    order_date            date          not null,
    due_date              date,
    job_id                int           references jobs(id) on delete set null,
    warehouse_id          int           references warehouses(id),
    finished_warehouse_id int           references warehouses(id),
    status                varchar(12)   not null default 'open' check (status in ('open', 'done', 'cancelled')),
    description           varchar(500),
    created_by            int,
    created_at            timestamptz   not null default now(),
    updated_by            int,
    updated_at            timestamptz,
    unique (company_id, code),
    check (due_date is null or due_date >= order_date)
);

create table if not exists production_order_lines (
    id        serial primary key,
    order_id  int           not null references production_orders(id) on delete cascade,
    line_no   int           not null,
    item_id   int           not null references items(id),
    quantity  numeric(18,3) not null check (quantity > 0),
    note      varchar(300)
);
create index if not exists ix_production_order_lines_order on production_order_lines(order_id);

create table if not exists production_order_materials (
    id           serial primary key,
    order_id     int           not null references production_orders(id) on delete cascade,
    line_id      int           not null references production_order_lines(id) on delete cascade,
    material_id  int           not null references items(id),
    per_unit     numeric(18,6) not null check (per_unit >= 0)
);
create index if not exists ix_production_order_materials_order on production_order_materials(order_id);

create table if not exists production_completions (
    id              serial primary key,
    order_id        int           not null references production_orders(id) on delete cascade,
    line_id         int           not null references production_order_lines(id) on delete cascade,
    completion_date date          not null,
    quantity        numeric(18,3) not null check (quantity > 0),
    note            varchar(300),
    created_by      int,
    created_at      timestamptz   not null default now()
);
create index if not exists ix_production_completions_order on production_completions(order_id);

alter table vouchers add column if not exists production_order_id int references production_orders(id);
create index if not exists ix_vouchers_production_order on vouchers(production_order_id) where production_order_id is not null;
