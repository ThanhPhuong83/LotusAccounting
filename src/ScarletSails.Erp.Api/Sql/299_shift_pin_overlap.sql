-- =====================================================================
-- 299_shift_pin_overlap: chế độ thả trên bảng giờ, ca.
--   Chèn (như 293): ghim giữ chỗ, việc khác dời ra sau. Chỉ giờ trống: lúc thả tìm khoảng trống đầu tiên đủ cho cả công đoạn rồi ghim chèn vào đó (không cần cột mới).
--   production_order_operations.shift_pin_overlap: ghim cho chồng — đặt đúng giờ ghim dù máy đã có việc, không giữ chỗ, việc khác không dời. Bỏ ghim thì về false.
-- =====================================================================
alter table production_order_operations add column shift_pin_overlap boolean not null default false;
