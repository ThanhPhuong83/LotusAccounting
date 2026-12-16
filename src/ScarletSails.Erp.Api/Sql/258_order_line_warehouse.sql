-- 258: kho nhận của từng dòng đơn mua hàng. Trống = chưa chọn, chọn khi lập hoá đơn mua.
alter table order_lines add column warehouse_id int references warehouses(id) on delete set null;
create index ix_order_lines_warehouse on order_lines (warehouse_id) where warehouse_id is not null;
