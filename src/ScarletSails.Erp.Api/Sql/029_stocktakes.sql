-- Kho: biên bản kiểm kê (chụp tồn sổ sách theo kho tại ngày, nhập số thực tế) → phiếu nhập kho hàng thừa (Có 3381) / xuất kho hàng thiếu (Nợ 1381).
create table stocktakes (
    id                  serial primary key,
    company_id          int           not null references companies(id) on delete cascade,
    stocktake_no        varchar(30)   not null,
    stocktake_date      date          not null,
    warehouse_id        int           not null references warehouses(id),
    description         text,
    members             text,
    status              varchar(10)   not null default 'draft' check (status in ('draft','done')),
    surplus_voucher_id  bigint references vouchers(id) on delete set null,
    shortage_voucher_id bigint references vouchers(id) on delete set null,
    created_by          int,
    created_at          timestamptz   not null default now(),
    updated_by          int,
    updated_at          timestamptz,
    unique (company_id, stocktake_no)
);

create table stocktake_lines (
    id            bigserial primary key,
    stocktake_id  int            not null references stocktakes(id) on delete cascade,
    item_id       int            not null references items(id),
    system_qty    numeric(18,3)  not null default 0,
    system_value  numeric(18,2)  not null default 0,
    actual_qty    numeric(18,3),
    note          text,
    unique (stocktake_id, item_id)
);
