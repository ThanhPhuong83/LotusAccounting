-- =====================================================================
-- 298_overtime_units: số máy làm thêm riêng của một lần làm thêm giờ (292).
--   work_center_overtime.units: số máy chạy trong khung làm thêm (trống = mọi máy của trung tâm). Năng lực làm thêm của ngày = giờ làm thêm × số máy này × hiệu suất;
--   xếp giờ, ca chỉ dùng chừng ấy làn (máy) trong khung làm thêm — việc trên các máy khác dừng ở khung và làm tiếp ở ca sau.
-- =====================================================================
alter table work_center_overtime add column units int check (units > 0);
