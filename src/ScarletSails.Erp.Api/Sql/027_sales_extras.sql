-- Bán hàng: báo giá (orders.kind = 'QT', chuyển thành đơn đặt hàng), nhân viên bán hàng trên báo giá / đơn / chứng từ bán.

alter table orders drop constraint orders_kind_check;
alter table orders add constraint orders_kind_check check (kind in ('SO','PO','QT'));

-- Báo giá: hiệu lực đến ngày; đơn đặt hàng lập từ báo giá nào (mỗi báo giá chuyển tối đa một đơn).
alter table orders add column valid_until date;
alter table orders add column source_order_id int references orders(id) on delete set null;
create unique index orders_source_order_uq on orders(source_order_id) where source_order_id is not null;

-- Nhân viên bán hàng = đối tượng có đánh dấu nhân viên (partners.is_employee).
alter table orders add column salesperson_id int references partners(id);
alter table vouchers add column salesperson_id int references partners(id);
create index vouchers_salesperson_idx on vouchers(company_id, salesperson_id) where salesperson_id is not null;
