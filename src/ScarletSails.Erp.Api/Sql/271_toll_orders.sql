-- =====================================================================
-- 271_toll_orders: nhận gia công cho khách (tuỳ chọn, mặc định tắt).
--   * company_settings.toll_processing: bật tính năng.
--   * toll_orders: đơn nhận gia công; mỗi đơn một vụ việc tập hợp chi phí. toll_order_lines: sản phẩm, đơn giá công. toll_order_materials: định mức vật tư một sản phẩm,
--     supplied = khách giao (theo dõi ở toll_docs), không thì vật tư của đơn vị (xuất kho như lệnh sản xuất thường). loss_rate: hao hụt cho phép.
--   * toll_docs / toll_doc_lines: sổ hàng của khách, chỉ số lượng, không bút toán, không vào tồn kho (TT 99/2025: hàng nhận gia công mở sổ chi tiết theo dõi, thuyết minh BCTC).
--     receive khách giao, use đưa vào sản xuất, restore nhập lại từ xưởng, return trả khách, loss hỏng / mất, carry_out / carry_in chuyển sang đơn khác của cùng khách,
--     keep phần được giữ (nhập kho của đơn vị bằng phiếu nhập voucher_id), scrap phế liệu trả khách (chỉ ghi nhận), deliver giao thành phẩm.
--     Thành phẩm chờ giao = báo hoàn thành của lệnh sản xuất thuộc đơn − đã giao.
--   * toll_invoices: hoá đơn tiền công lập từ đơn. toll_settlements: quyết toán vật tư, phần dùng quá mức và cách xử lý.
--   * production_orders.toll_order_id: lệnh sản xuất của đơn gia công — thành phẩm là hàng của khách, không nhập kho, không là nguồn khi hoạch định.
-- =====================================================================

alter table company_settings add column toll_processing boolean not null default false;

create table toll_orders (
    id            serial primary key,
    company_id    int          not null references companies(id) on delete cascade,
    order_no      varchar(30)  not null,
    order_date    date         not null,
    due_date      date,
    material_date date,
    partner_id    int          not null references partners(id),
    contract_no   varchar(60),
    currency      varchar(3)   not null default 'VND',
    warehouse_id  int          references warehouses(id),
    fee_item_id   int          not null references items(id),
    job_id        int          not null references jobs(id),
    scrap_rule    varchar(6)   not null default 'return' check (scrap_rule in ('return', 'keep')),
    description   varchar(500),
    status        varchar(10)  not null default 'open' check (status in ('open', 'done', 'cancelled')),
    created_by    int,
    created_at    timestamptz  not null default now(),
    updated_by    int,
    updated_at    timestamptz,
    unique (company_id, order_no),
    check (due_date is null or due_date >= order_date)
);
create index ix_toll_orders_partner on toll_orders (company_id, partner_id);
create unique index ux_toll_orders_job on toll_orders (job_id);

create table toll_order_lines (
    id       serial primary key,
    order_id int            not null references toll_orders(id) on delete cascade,
    line_no  int            not null,
    item_id  int            not null references items(id),
    quantity numeric(18,3)  not null check (quantity > 0),
    price    numeric(18,4)  not null default 0 check (price >= 0),
    vat_rate numeric(5,2),
    note     varchar(300),
    unique (order_id, item_id)
);

create table toll_order_materials (
    id        serial primary key,
    line_id   int            not null references toll_order_lines(id) on delete cascade,
    item_id   int            not null references items(id),
    per_unit  numeric(20,8)  not null check (per_unit > 0),
    loss_rate numeric(7,3)   not null default 0 check (loss_rate >= 0 and loss_rate < 100),
    supplied  boolean        not null default true,
    unique (line_id, item_id, supplied)
);

alter table production_orders add column toll_order_id int references toll_orders(id);
create index ix_production_orders_toll on production_orders (toll_order_id) where toll_order_id is not null;

create table toll_docs (
    id                  serial primary key,
    company_id          int          not null references companies(id) on delete cascade,
    order_id            int          not null references toll_orders(id) on delete cascade,
    doc_no              varchar(30)  not null,
    kind                varchar(10)  not null check (kind in ('receive', 'use', 'restore', 'return', 'loss', 'carry_out', 'carry_in', 'keep', 'scrap', 'deliver')),
    doc_date            date         not null,
    production_order_id int          references production_orders(id),
    other_order_id      int          references toll_orders(id),
    pair_id             int          references toll_docs(id) on delete cascade,
    voucher_id          bigint       references vouchers(id),
    partner_doc         varchar(100),
    person              varchar(150),
    reason              varchar(500),
    note                varchar(500),
    created_by          int,
    created_at          timestamptz  not null default now(),
    unique (company_id, doc_no)
);
create index ix_toll_docs_order on toll_docs (order_id, doc_date);

create table toll_doc_lines (
    id         serial primary key,
    doc_id     int           not null references toll_docs(id) on delete cascade,
    item_id    int           not null references items(id),
    quantity   numeric(18,3) not null check (quantity > 0),
    lot_no     varchar(60)   not null default '',
    spec       varchar(200),
    unit_value numeric(18,2) check (unit_value >= 0)
);
create index ix_toll_doc_lines_doc on toll_doc_lines (doc_id);

create table toll_invoices (
    id         serial primary key,
    order_id   int           not null references toll_orders(id) on delete cascade,
    voucher_id bigint        not null references vouchers(id) on delete cascade,
    line_id    int           not null references toll_order_lines(id),
    quantity   numeric(18,3) not null check (quantity > 0),
    unique (voucher_id, line_id)
);
create index ix_toll_invoices_order on toll_invoices (order_id);

create table toll_settlements (
    id          serial primary key,
    order_id    int           not null unique references toll_orders(id) on delete cascade,
    settle_date date          not null,
    voucher_id  bigint        references vouchers(id),
    note        varchar(500),
    detail      jsonb         not null,
    created_by  int,
    created_at  timestamptz   not null default now()
);
