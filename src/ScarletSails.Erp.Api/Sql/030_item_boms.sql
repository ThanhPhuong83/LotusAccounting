-- Giá thành: định mức nguyên vật liệu cho một đơn vị thành phẩm (xuất NVL theo định mức, so sánh thực tế với định mức).
create table item_boms (
    id          serial primary key,
    company_id  int            not null references companies(id) on delete cascade,
    product_id  int            not null references items(id) on delete cascade,
    material_id int            not null references items(id),
    quantity    numeric(18,6)  not null check (quantity > 0),
    loss_rate   numeric(9,4)   not null default 0 check (loss_rate >= 0 and loss_rate < 100),
    note        text,
    unique (product_id, material_id),
    check (product_id <> material_id)
);
create index item_boms_company_idx on item_boms(company_id, product_id);
