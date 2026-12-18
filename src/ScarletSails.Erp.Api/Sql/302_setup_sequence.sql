-- =====================================================================
-- 302_setup_sequence: tự gom việc cùng nhóm chuẩn bị trên bảng giờ, ca, bật theo trung tâm công việc.
--   Trung tâm bật: trong mỗi ngày của lịch ngày, bảng giờ, ca đổi thứ tự các việc của trung tâm để chạy liền các việc cùng nhóm chuẩn bị,
--   hết nhóm thì chọn việc mất ít giờ máy nhất (chờ + chuẩn bị theo ma trận); không kéo việc sang ngày khác.
-- =====================================================================
alter table work_centers add column setup_sequence boolean not null default false;
