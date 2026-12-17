-- =====================================================================
-- 279_machine_data_practice: kết nối máy theo cách các hệ thống điều hành xưởng đang dùng.
--   * machine_counter_samples: số cộng dồn của bộ thu kèm mốc thời gian (mỗi lần gửi); số của lượt làm = số lúc kết thúc − số lúc bắt đầu (không chia theo phút).
--   * machine_links.offline_seconds: không nhận số liệu quá bao lâu thì máy là mất tín hiệu (trạng thái riêng, không tính là dừng máy).
--   * Ngưỡng tự ghi dừng máy mặc định 180 giây (dừng ngắn hơn là dừng vặt, tính vào hiệu suất).
--   * machine_gateways: chứng thư của bộ thu, chứng thư máy chủ OPC UA bị từ chối (chờ tin cậy), danh sách đã tin cậy; số dòng bị bỏ, bị cách ly ở bộ thu.
--   * company_settings.machine_retention_days: giữ số liệu máy (phút, mẫu, trạng thái) bao nhiêu ngày; trống = giữ hết.
--   * shopfloor_downtimes.maintenance_order_id: lệnh bảo trì lập từ lần dừng máy.
-- =====================================================================

create table machine_counter_samples (
    station_id int           not null references shopfloor_stations(id) on delete cascade,
    at         timestamptz   not null,
    odometer   numeric(18,3) not null check (odometer >= 0),
    primary key (station_id, at)
);

alter table machine_links add column offline_seconds int not null default 180 check (offline_seconds between 30 and 86400);
alter table machine_links alter column min_stop_seconds set default 180;

alter table machine_gateways
    add column own_cert      jsonb,
    add column rejected_certs jsonb,
    add column trusted_certs text[] not null default '{}',
    add column dropped       int,
    add column quarantined   int;

alter table company_settings
    add column machine_retention_days int check (machine_retention_days is null or machine_retention_days >= 30),
    add column machine_pruned_at timestamptz;

alter table shopfloor_downtimes add column maintenance_order_id int references maintenance_orders(id) on delete set null;
