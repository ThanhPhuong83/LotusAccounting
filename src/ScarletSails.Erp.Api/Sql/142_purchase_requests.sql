-- =====================================================================
-- 142_purchase_requests: đề nghị mua hàng → báo giá nhà cung cấp → so sánh → đơn mua hàng.
--   orders.kind thêm 'PR' (đề nghị mua hàng — đối tượng là người đề nghị, nhân viên) và 'RQ' (báo giá của nhà cung cấp).
--   orders.request_id: báo giá NCC / đơn mua lập theo đề nghị nào; order_lines.request_line_id: dòng đề nghị tương ứng.
--   Đơn mua lập từ báo giá NCC ghi source_order_id = báo giá (mỗi báo giá một đơn mua, như báo giá bán → đơn đặt hàng).
--   Đơn mua theo đề nghị thuộc quy trình phê duyệt (doc_types 'PR') chỉ lập được khi đề nghị đã duyệt xong.
-- =====================================================================

alter table orders drop constraint orders_kind_check;
alter table orders add constraint orders_kind_check check (kind in ('SO', 'PO', 'QT', 'PR', 'RQ'));

alter table orders add column if not exists request_id int references orders(id) on delete set null;
create index if not exists ix_orders_request on orders (request_id) where request_id is not null;

alter table order_lines add column if not exists request_line_id bigint references order_lines(id) on delete set null;
create index if not exists ix_order_lines_request on order_lines (request_line_id) where request_line_id is not null;
