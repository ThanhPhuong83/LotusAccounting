-- Lô xuất của hàng tính giá đích danh trên lệnh lắp ráp / tháo dỡ: dòng linh kiện (lắp ráp) hoặc hàng đem tháo (tháo dỡ) chọn lô — dòng nhập
-- (source_line_id) hoặc tồn đầu kỳ (source_opening_id); để trống thì khi thực hiện tự chọn lô nhập trước xuất trước và lưu lại.
alter table assembly_order_lines add column source_line_id bigint references trade_lines(id) on delete set null;
alter table assembly_order_lines add column source_opening_id int references item_openings(id) on delete set null;
alter table assembly_orders add column source_line_id bigint references trade_lines(id) on delete set null;
alter table assembly_orders add column source_opening_id int references item_openings(id) on delete set null;
