-- =====================================================================
-- 003_trade: Bán hàng, Mua hàng, Tồn kho (đợt 2).
-- Chứng từ hàng hoá dùng chung bảng vouchers (loại HD/TL/MH/TM/NK/XK/CK);
-- dòng hàng ở trade_lines, bút toán sinh tự động vào voucher_lines/ledger_entries,
-- biến động kho ở stock_entries (chỉ khi đã ghi sổ).
-- =====================================================================

create table item_groups (
    id         serial primary key,
    company_id int          not null references companies(id) on delete cascade,
    code       varchar(30)  not null,
    name       varchar(200) not null,
    is_active  boolean      not null default true,
    unique (company_id, code)
);

-- item_type: goods (hàng hoá) / material (NVL) / finished (thành phẩm) / tool (CCDC) / service (dịch vụ, không theo dõi kho)
create table items (
    id                serial primary key,
    company_id        int           not null references companies(id) on delete cascade,
    code              varchar(40)   not null,
    name              varchar(300)  not null,
    unit              varchar(30)   not null default 'Cái',
    item_type         varchar(10)   not null default 'goods'
                      check (item_type in ('goods','material','finished','tool','service')),
    group_id          int references item_groups(id),
    inventory_account varchar(20),
    revenue_account   varchar(20),
    cogs_account      varchar(20),
    expense_account   varchar(20),
    vat_rate          numeric(5,2),             -- null = không chịu thuế
    sale_price        numeric(18,2) not null default 0,
    purchase_price    numeric(18,2) not null default 0,
    min_stock         numeric(18,3) not null default 0,
    barcode           varchar(60),
    note              text,
    is_active         boolean       not null default true,
    unique (company_id, code)
);

create table warehouses (
    id         serial primary key,
    company_id int          not null references companies(id) on delete cascade,
    code       varchar(30)  not null,
    name       varchar(200) not null,
    address    text,
    keeper     varchar(150),
    is_active  boolean      not null default true,
    unique (company_id, code)
);

-- Tồn kho đầu kỳ tại ngày bắt đầu sử dụng.
create table item_openings (
    id           serial primary key,
    company_id   int           not null references companies(id) on delete cascade,
    item_id      int           not null references items(id),
    warehouse_id int           not null references warehouses(id),
    quantity     numeric(18,3) not null default 0,
    value        numeric(18,2) not null default 0,
    unique (company_id, item_id, warehouse_id)
);

-- Đơn đặt hàng (SO) / đơn mua hàng (PO): không hạch toán.
create table orders (
    id             serial primary key,
    company_id     int           not null references companies(id) on delete cascade,
    kind           char(2)       not null check (kind in ('SO','PO')),
    order_no       varchar(30)   not null,
    order_date     date          not null,
    delivery_date  date,
    partner_id     int           not null references partners(id),
    description    text,
    status         varchar(10)   not null default 'open' check (status in ('draft','open','done','cancelled')),
    total_goods    numeric(18,2) not null default 0,
    total_discount numeric(18,2) not null default 0,
    total_vat      numeric(18,2) not null default 0,
    total_amount   numeric(18,2) not null default 0,
    created_by     int,
    created_at     timestamptz   not null default now(),
    updated_by     int,
    updated_at     timestamptz,
    unique (company_id, kind, order_no)
);

create table order_lines (
    id              bigserial primary key,
    order_id        int           not null references orders(id) on delete cascade,
    line_no         int           not null,
    item_id         int           not null references items(id),
    description     text,
    quantity        numeric(18,3) not null,
    unit_price      numeric(18,2) not null default 0,
    amount          numeric(18,2) not null default 0,
    discount_rate   numeric(5,2)  not null default 0,
    discount_amount numeric(18,2) not null default 0,
    vat_rate        numeric(5,2),
    vat_amount      numeric(18,2) not null default 0
);
create index ix_order_lines_order on order_lines (order_id);

alter table vouchers
    add column invoice_series varchar(20),
    add column invoice_no     varchar(30),
    add column invoice_date   date,
    add column due_date       date,
    add column contra_account varchar(20),           -- TK đối ứng của nhập/xuất kho khác
    add column order_id       int references orders(id),
    add column total_goods    numeric(18,2) not null default 0,
    add column total_discount numeric(18,2) not null default 0,
    add column total_vat      numeric(18,2) not null default 0,
    add column total_cost     numeric(18,2) not null default 0;

create table trade_lines (
    id              bigserial primary key,
    voucher_id      bigint        not null references vouchers(id) on delete cascade,
    line_no         int           not null,
    item_id         int           not null references items(id),
    warehouse_id    int references warehouses(id),
    to_warehouse_id int references warehouses(id),   -- chỉ dùng cho chuyển kho
    description     text,
    quantity        numeric(18,3) not null,
    unit_price      numeric(18,2) not null default 0,
    amount          numeric(18,2) not null default 0,
    discount_rate   numeric(5,2)  not null default 0,
    discount_amount numeric(18,2) not null default 0,
    vat_rate        numeric(5,2),
    vat_amount      numeric(18,2) not null default 0,
    unit_cost       numeric(18,4) not null default 0,
    cost_amount     numeric(18,2) not null default 0,
    account         varchar(20),                     -- TK hàng/chi phí (mua) hoặc doanh thu (bán) đã dùng
    job_id          int references jobs(id),
    order_line_id   bigint references order_lines(id) on delete set null
);
create index ix_trade_lines_voucher on trade_lines (voucher_id);
create index ix_trade_lines_order_line on trade_lines (order_line_id);

create table stock_entries (
    id            bigserial primary key,
    company_id    int           not null references companies(id) on delete cascade,
    voucher_id    bigint        not null references vouchers(id) on delete cascade,
    trade_line_id bigint        not null references trade_lines(id) on delete cascade,
    item_id       int           not null references items(id),
    warehouse_id  int           not null references warehouses(id),
    posting_date  date          not null,
    voucher_type  varchar(4)    not null,
    voucher_no    varchar(30)   not null,
    qty_in        numeric(18,3) not null default 0,
    qty_out       numeric(18,3) not null default 0,
    value_in      numeric(18,2) not null default 0,
    value_out     numeric(18,2) not null default 0
);
create index ix_stock_item_date on stock_entries (company_id, item_id, posting_date);
create index ix_stock_wh_item   on stock_entries (company_id, warehouse_id, item_id, posting_date);
create index ix_stock_voucher   on stock_entries (voucher_id);

-- Kho mặc định cho các đơn vị đã có.
insert into warehouses (company_id, code, name)
select id, 'KHO1', 'Kho chính' from companies
on conflict do nothing;
