-- =====================================================================
-- 287_work_center_cost_job: phân xưởng tập hợp chi phí chung.
--   work_centers.cost_job_id: vụ việc tập hợp chi phí sản xuất chung của trung tâm (mỗi trung tâm một vụ việc, một vụ việc phục vụ nhiều trung tâm = phân xưởng).
--   Tính giá thành theo vụ việc: chi phí ghi vụ việc phân xưởng (không chọn tính giá thành) chỉ phân bổ cho các vụ việc có báo cáo công đoạn tại trung tâm của
--   phân xưởng trong tháng, theo giờ công (TK 622) hoặc giờ máy (TK khác) tại các trung tâm đó. Công suất bình thường của phân xưởng (286) không chọn trung tâm
--   thì lấy các trung tâm gắn vụ việc này.
-- =====================================================================
alter table work_centers add column cost_job_id int references jobs(id) on delete set null;
create index ix_work_centers_cost_job on work_centers (cost_job_id) where cost_job_id is not null;
