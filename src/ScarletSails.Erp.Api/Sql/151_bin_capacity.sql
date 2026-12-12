-- =====================================================================
-- 151_bin_capacity: sức chứa vị trí trong kho.
--   capacity: tổng số lượng tối đa của vị trí (cộng mọi mặt hàng, theo đơn vị cơ bản); trống = không giới hạn.
--   capacity_block: chặn chứng từ / phiếu điều chuyển làm vị trí vượt sức chứa (không bật = chỉ hiện còn trống / đầy để cảnh báo).
--   Kiểm kê không bị chặn (ghi nhận thực tế).
-- =====================================================================

alter table warehouse_bins add column if not exists capacity numeric(18,3);
alter table warehouse_bins add column if not exists capacity_block boolean not null default false;
alter table warehouse_bins drop constraint if exists warehouse_bins_capacity_check;
alter table warehouse_bins add constraint warehouse_bins_capacity_check check (capacity is null or capacity > 0);
