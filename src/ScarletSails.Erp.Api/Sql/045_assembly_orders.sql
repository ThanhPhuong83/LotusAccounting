-- Lắp ráp / tháo dỡ hàng hoá: lệnh (hàng, số lượng, kho) + dòng linh kiện; thực hiện sinh phiếu xuất kho (Nợ 154) và phiếu nhập kho (Có 154).
create table assembly_orders (
    id             serial primary key,
    company_id     int            not null references companies(id) on delete cascade,
    kind           varchar(12)    not null check (kind in ('assemble', 'disassemble')),
    order_no       varchar(30)    not null,
    order_date     date           not null,
    product_id     int            not null references items(id),
    quantity       numeric(18,3)  not null check (quantity > 0),
    warehouse_id   int            not null references warehouses(id),
    description    text,
    status         varchar(10)    not null default 'draft' check (status in ('draft', 'done')),
    done_date      date,
    out_voucher_id bigint references vouchers(id) on delete set null,
    in_voucher_id  bigint references vouchers(id) on delete set null,
    created_by     int,
    created_at     timestamptz    not null default now(),
    unique (company_id, order_no)
);
create index assembly_orders_company_idx on assembly_orders(company_id, order_date);
create index assembly_orders_out_idx on assembly_orders(out_voucher_id) where out_voucher_id is not null;
create index assembly_orders_in_idx on assembly_orders(in_voucher_id) where in_voucher_id is not null;

create table assembly_order_lines (
    id           serial primary key,
    order_id     int            not null references assembly_orders(id) on delete cascade,
    line_no      int            not null,
    item_id      int            not null references items(id),
    quantity     numeric(18,3)  not null check (quantity > 0),
    warehouse_id int            not null references warehouses(id),
    weight       numeric(18,2)  not null default 0   -- tháo dỡ: tỷ trọng chia giá trị (giá mua × số lượng), lưu khi thực hiện
);
create index assembly_order_lines_order_idx on assembly_order_lines(order_id);
