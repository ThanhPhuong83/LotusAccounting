-- 140: đơn vị tính quy đổi của mặt hàng (thùng = 24 cái…): hệ số = số đơn vị cơ bản (items.unit) trong 1 đơn vị quy đổi; đơn vị mặc định khi bán / khi mua.
-- Dòng chứng từ hàng / đơn hàng lưu đơn vị đã nhập, hệ số lúc lập, số lượng và đơn giá theo đơn vị đó; quantity / unit_price vẫn theo đơn vị cơ bản (kho, giá vốn).
create table if not exists item_units (
    id                  serial primary key,
    company_id          int           not null references companies(id) on delete cascade,
    item_id             int           not null references items(id) on delete cascade,
    unit                varchar(30)   not null,
    factor              numeric(18,6) not null check (factor > 0),
    is_sale_default     boolean       not null default false,
    is_purchase_default boolean       not null default false,
    barcode             varchar(60),
    unique (item_id, unit)
);
create unique index if not exists ux_item_units_sale on item_units (item_id) where is_sale_default;
create unique index if not exists ux_item_units_purchase on item_units (item_id) where is_purchase_default;

alter table trade_lines add column if not exists uom        varchar(30);
alter table trade_lines add column if not exists uom_factor numeric(18,6);
alter table trade_lines add column if not exists uom_qty    numeric(18,3);
alter table trade_lines add column if not exists uom_price  numeric(18,2);
alter table order_lines add column if not exists uom        varchar(30);
alter table order_lines add column if not exists uom_factor numeric(18,6);
alter table order_lines add column if not exists uom_qty    numeric(18,3);
alter table order_lines add column if not exists uom_price  numeric(18,2);
