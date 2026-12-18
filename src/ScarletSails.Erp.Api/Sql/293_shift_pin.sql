-- =====================================================================
-- 293_shift_pin: kéo thả trên bảng giờ, ca — ghim công đoạn vào giờ bắt đầu người lập lịch chọn.
--   production_order_operations.shift_pin_at: giờ bắt đầu đã ghim (giờ Việt Nam lưu timestamptz). Xếp giờ, ca đặt công đoạn ghim trước các việc khác
--     (sau việc đang chạy ở trạm), từ giờ ghim hoặc giờ trống kế tiếp; việc khác dời ra sau khung đã ghim, không chen giữa. Lịch ngày của công đoạn ghim lấy theo giờ đã xếp.
--   shift_pin_set_at: lúc ghim — ghim trước giữ chỗ, ghim sau vào giờ đã ghim thì lấy giờ trống kế tiếp (không đẩy ghim cũ).
--     Bỏ ghim khi dời ngày, lập lại lịch, đổi công đoạn của lệnh hoặc người dùng bỏ ghim.
-- =====================================================================
alter table production_order_operations add column shift_pin_at timestamptz, add column shift_pin_set_at timestamptz;
