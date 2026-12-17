-- =====================================================================
-- 266: Phụ phẩm, phế liệu thu hồi; vật tư vượt mức bình thường (kỹ thuật sản phẩm đợt 3).
--   * bom_byproducts: phụ phẩm, phế liệu dự kiến của một bản định mức; quantity tính cho base_quantity sản phẩm như bom_lines; price = giá thu hồi ước tính.
--   * production_order_byproducts: chụp lại lúc lập lệnh, per_unit cho 1 sản phẩm.
--   * vouchers.recovery: phiếu nhập kho thu hồi (Nợ 152, 155 / Có 154) - giảm chi phí NVL của giá thành, không phải nhập thành phẩm.
--   * company_settings.material_excess_rate: % vượt định mức còn coi là bình thường; trống = không gợi ý.
--   * costing_elements.recovered: số thu hồi trừ vào khoản mục 621.
--   * costing_excess: vật tư vượt mức bình thường kế toán đã xác nhận khi tính giá thành (Nợ 632 / Có 621), xoá theo lần tính.
-- =====================================================================

create table bom_byproducts (
    id         serial primary key,
    company_id int           not null references companies(id) on delete cascade,
    version_id int           not null references bom_versions(id) on delete cascade,
    line_no    int           not null,
    item_id    int           not null references items(id),
    quantity   numeric(18,6) not null check (quantity > 0),
    price      numeric(18,2) check (price >= 0),
    note       varchar(300),
    unique (version_id, item_id)
);
create index ix_bom_byproducts_item on bom_byproducts(company_id, item_id);

create table production_order_byproducts (
    id       serial primary key,
    order_id int            not null references production_orders(id) on delete cascade,
    line_id  int            not null references production_order_lines(id) on delete cascade,
    item_id  int            not null references items(id),
    per_unit numeric(20,10) not null,
    price    numeric(18,2)
);
create index ix_production_order_byproducts_order on production_order_byproducts(order_id);
create index ix_production_order_byproducts_line on production_order_byproducts(line_id);

alter table vouchers add column recovery boolean not null default false;
alter table company_settings add column material_excess_rate numeric(7,2) check (material_excess_rate >= 0);
alter table costing_elements add column recovered numeric(18,2) not null default 0;

create table costing_excess (
    id            serial primary key,
    period_job_id int           not null references period_jobs(id) on delete cascade,
    company_id    int           not null references companies(id) on delete cascade,
    year          int           not null,
    month         int           not null check (month between 1 and 12),
    order_id      int           references production_orders(id) on delete set null,
    material_id   int           not null references items(id),
    account       varchar(20)   not null,
    job_id        int,
    quantity      numeric(18,3) not null default 0,
    amount        numeric(18,2) not null check (amount > 0),
    reason        varchar(500)  not null
);
create index ix_costing_excess_run on costing_excess(period_job_id);
create index ix_costing_excess_order on costing_excess(company_id, order_id, material_id);

-- Phiếu kế toán ghi phần vật tư vượt mức (Nợ 632 / Có 621) của lần tính giá thành; tách khỏi chứng từ kết chuyển GT để báo cáo lãi lỗ theo vụ việc, ngân sách đọc được.
alter table period_jobs add column voucher3_id bigint references vouchers(id) on delete set null;
