-- =====================================================================
-- 148_warehouse_bins: vị trí trong kho (ngăn, kệ, ô).
--   warehouse_bins: danh mục vị trí theo kho (mã duy nhất trong kho). warehouses.require_bin: dòng nhập / xuất / chuyển của kho phải ghi vị trí.
--   trade_lines.bin_id: vị trí lấy hàng (xuất, chuyển đi) / để hàng (nhập); to_bin_id: vị trí ở kho đến (chuyển kho).
--   stock_entries.bin_id: vị trí của từng bút toán kho (ghi khi ghi sổ) — tồn theo vị trí = cộng theo bin_id; null = chưa xếp vị trí (gồm tồn đầu kỳ).
--   bin_moves / bin_move_lines: phiếu điều chuyển vị trí trong cùng kho (xếp hàng tồn đầu kỳ, đổi kệ) — chỉ số lượng, không giá trị, không ghi sổ cái.
-- =====================================================================

create table if not exists warehouse_bins (
    id            serial primary key,
    company_id    int           not null references companies(id) on delete cascade,
    warehouse_id  int           not null references warehouses(id) on delete cascade,
    code          varchar(30)   not null,
    name          varchar(200),
    note          varchar(500),
    is_active     boolean       not null default true,
    unique (warehouse_id, code)
);
create index if not exists ix_warehouse_bins_company on warehouse_bins (company_id, warehouse_id);

alter table warehouses add column if not exists require_bin boolean not null default false;

alter table trade_lines add column if not exists bin_id int references warehouse_bins(id);
alter table trade_lines add column if not exists to_bin_id int references warehouse_bins(id);
alter table stock_entries add column if not exists bin_id int references warehouse_bins(id);
create index if not exists ix_stock_bin on stock_entries (company_id, item_id, warehouse_id, posting_date) where bin_id is not null;

create table if not exists bin_moves (
    id            serial primary key,
    company_id    int           not null references companies(id) on delete cascade,
    move_no       varchar(30)   not null,
    move_date     date          not null,
    warehouse_id  int           not null references warehouses(id),
    description   varchar(500),
    created_by    int,
    created_at    timestamptz   not null default now(),
    updated_by    int,
    updated_at    timestamptz,
    unique (company_id, move_no)
);

create table if not exists bin_move_lines (
    id            serial primary key,
    move_id       int           not null references bin_moves(id) on delete cascade,
    line_no       int           not null,
    item_id       int           not null references items(id),
    from_bin_id   int           references warehouse_bins(id),
    to_bin_id     int           references warehouse_bins(id),
    quantity      numeric(18,3) not null check (quantity > 0),
    note          varchar(300),
    check (from_bin_id is distinct from to_bin_id)
);
create index if not exists ix_bin_move_lines_move on bin_move_lines (move_id);
create index if not exists ix_bin_move_lines_item on bin_move_lines (item_id);
