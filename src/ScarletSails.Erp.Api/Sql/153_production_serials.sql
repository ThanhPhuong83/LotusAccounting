-- =====================================================================
-- 153_production_serials: serial cho phiếu kho do lệnh lắp ráp / tháo dỡ lập (144 / 150).
--   assembly_orders.serials: serial của hàng chính — lắp ráp: serial hàng lắp xong (nhập mới); tháo dỡ: serial hàng đem tháo (đang ở kho).
--   assembly_order_lines.serials: serial của linh kiện — lắp ráp: serial linh kiện lấy ra (đang ở kho); tháo dỡ: serial linh kiện thu hồi (nhập mới).
--   Lưu số serial (chữ); ghi vào trade_line_serials khi thực hiện lệnh. Tính giá thành ghi serial thành phẩm theo từng lượt chạy (detail của period_jobs).
-- =====================================================================

alter table assembly_orders add column if not exists serials varchar(60)[];
alter table assembly_order_lines add column if not exists serials varchar(60)[];
