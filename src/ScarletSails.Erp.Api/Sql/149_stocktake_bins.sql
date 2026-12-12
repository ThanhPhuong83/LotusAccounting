-- =====================================================================
-- 149_stocktake_bins: kiểm kê theo vị trí trong kho.
--   stocktakes.by_bin: biên bản đếm theo từng vị trí (kho có khai báo vị trí) — mỗi dòng là mặt hàng × vị trí (bin_id null = chưa xếp vị trí).
--   stocktakes.bin_move_id: phiếu điều chuyển vị trí tự lập khi xử lý chênh lệch (hàng thừa ở vị trí này, thiếu ở vị trí kia của cùng mặt hàng).
-- =====================================================================

alter table stocktakes add column if not exists by_bin boolean not null default false;
alter table stocktakes add column if not exists bin_move_id int references bin_moves(id) on delete set null;

alter table stocktake_lines add column if not exists bin_id int references warehouse_bins(id);
alter table stocktake_lines drop constraint if exists stocktake_lines_stocktake_id_item_id_key;
create unique index if not exists ux_stocktake_lines_item_bin on stocktake_lines (stocktake_id, item_id, coalesce(bin_id, 0));
