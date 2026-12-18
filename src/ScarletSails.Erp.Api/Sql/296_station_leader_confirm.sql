-- =====================================================================
-- 296_station_leader_confirm: tổ trưởng duyệt sản lượng công nhân ngay tại trạm.
--   * shopfloor_workers.is_leader: công nhân là tổ trưởng của tổ ghi ở cột team. Tại trạm, tổ trưởng nhập mã (hoặc quét thẻ) và PIN để xem,
--     xác nhận, bỏ xác nhận, sửa có lý do sản lượng 7 ngày gần nhất của người cùng tổ (tháng chưa chốt); không tự duyệt dòng của chính mình.
--   * production_report_workers.confirmed_worker_id, confirmed_station_id: tổ trưởng, trạm đã xác nhận (confirmed_by = người dùng văn phòng; một trong hai).
--   * production_worker_output_history.worker_id, station_id: việc làm tại trạm (user_id trống).
-- =====================================================================
alter table shopfloor_workers add column is_leader boolean not null default false;

alter table production_report_workers
    add column confirmed_worker_id  int references shopfloor_workers(id),
    add column confirmed_station_id int references shopfloor_stations(id) on delete set null;

alter table production_worker_output_history
    add column worker_id  int references shopfloor_workers(id),
    add column station_id int references shopfloor_stations(id) on delete set null;
