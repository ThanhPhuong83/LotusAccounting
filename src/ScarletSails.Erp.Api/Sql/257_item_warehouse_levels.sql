-- 257: tồn tối thiểu, tối đa theo từng kho. Mức trên mặt hàng (items.min_stock / max_stock) là mức chung cả đơn vị.
create table item_warehouse_levels (
    company_id   int           not null references companies(id) on delete cascade,
    item_id      int           not null references items(id) on delete cascade,
    warehouse_id int           not null references warehouses(id) on delete cascade,
    min_stock    numeric(18,3) not null default 0 check (min_stock >= 0),
    max_stock    numeric(18,3) not null default 0 check (max_stock = 0 or max_stock >= min_stock),
    primary key (item_id, warehouse_id),
    check (min_stock > 0 or max_stock > 0)
);
create index ix_item_warehouse_levels_company on item_warehouse_levels (company_id, warehouse_id);

-- Tồn tối thiểu để xét đặt mua, cảnh báo: cả đơn vị (p_wh null) = số lớn hơn giữa mức chung và tổng mức các kho;
-- một số kho: tổng mức của các kho đó, mặt hàng chưa khai theo kho thì mức chung.
create function item_min_stock(p_item int, p_wh int[]) returns numeric language sql stable as $$
    select case when count(l.*) = 0 then i.min_stock
                when p_wh is null then greatest(i.min_stock, sum(l.min_stock))
                else coalesce(sum(l.min_stock) filter (where l.warehouse_id = any(p_wh)), 0) end
    from items i left join item_warehouse_levels l on l.item_id = i.id where i.id = p_item group by i.id
$$;

-- Tồn tối đa cả đơn vị: kho không khai tối đa thì tính bằng mức tối thiểu của kho đó.
create function item_max_stock(p_item int) returns numeric language sql stable as $$
    select greatest(i.max_stock, coalesce(sum(greatest(l.max_stock, l.min_stock)), 0))
    from items i left join item_warehouse_levels l on l.item_id = i.id where i.id = p_item group by i.id
$$;
