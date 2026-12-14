-- 212: Báo email khi đăng nhập từ thiết bị mới.
--   login_policy.new_device_alert: bật / tắt; device_alert_company_id: cấu hình thư của đơn vị dùng để gửi.
--   login_devices: thiết bị đã đăng nhập của từng tài khoản (mã thiết bị trình duyệt đã băm SHA-256; không có mã → băm trình duyệt).
--   Lần đầu một tài khoản đăng nhập (chưa có thiết bị nào) chỉ ghi nhận, không báo.
alter table login_policy
    add column new_device_alert        boolean not null default false,
    add column device_alert_company_id int references companies(id) on delete set null;

create table login_devices (
    user_id     int         not null references users(id) on delete cascade,
    device_hash char(64)    not null,
    first_at    timestamptz not null default now(),
    last_at     timestamptz not null default now(),
    last_ip     varchar(64),
    user_agent  varchar(400),
    primary key (user_id, device_hash)
);
