-- =====================================================================
-- 280_shopfloor_practice: điều hành xưởng theo cách các hệ thống đang dùng.
--   * shopfloor_shift_breaks: giờ nghỉ trong ca có giờ bắt đầu, kết thúc (trừ đúng khoảng đó khỏi thời gian có kế hoạch); ca không khai giờ nghỉ thì giữ số phút nghỉ.
--   * routing_operations.stop_seconds: ngưỡng tự ghi dừng máy riêng cho sản phẩm ở công đoạn này; trống = ngưỡng của máy.
--   * shopfloor_workers.badge_no, company_settings.station_login: đăng nhập trạm bằng mã nhân viên + PIN, hoặc chỉ quét thẻ (mã thẻ riêng từng người).
-- =====================================================================
create table shopfloor_shift_breaks (
    id         serial primary key,
    shift_id   int    not null references shopfloor_shifts(id) on delete cascade,
    start_time time   not null,
    end_time   time   not null
);
create index ix_shopfloor_shift_breaks_shift on shopfloor_shift_breaks(shift_id);

alter table routing_operations add column stop_seconds int check (stop_seconds between 0 and 86400);

alter table shopfloor_workers add column badge_no varchar(64);
create unique index ux_shopfloor_workers_badge on shopfloor_workers(company_id, badge_no) where badge_no is not null;
alter table company_settings add column station_login varchar(10) not null default 'pin' check (station_login in ('pin', 'badge'));
