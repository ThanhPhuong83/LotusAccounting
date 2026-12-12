-- =====================================================================
-- 150_assembly_bins: vị trí trong kho trên lệnh lắp ráp / tháo dỡ.
--   assembly_orders.bin_id: vị trí của hàng chính (lắp ráp: nơi để hàng lắp xong; tháo dỡ: nơi lấy hàng đem tháo) — thuộc kho của lệnh.
--   assembly_order_lines.bin_id: vị trí của linh kiện (lắp ráp: nơi lấy; tháo dỡ: nơi để) — thuộc kho của dòng.
-- Khi thực hiện lệnh, vị trí đi xuống dòng phiếu xuất / nhập kho tự lập. Phiếu nhập thành phẩm do Tính giá thành lập nhận vị trí từ ô nhập
-- (lưu trong kết quả tính, không cần cột).
-- =====================================================================

alter table assembly_orders add column if not exists bin_id int references warehouse_bins(id);
alter table assembly_order_lines add column if not exists bin_id int references warehouse_bins(id);
