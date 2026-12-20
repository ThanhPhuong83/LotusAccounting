-- 320: thiết bị nhận thông báo đẩy của app điện thoại ERP (Android / iOS). Mỗi mã thiết bị (token Firebase) thuộc một người dùng;
-- đăng nhập trên máy khác thì mã chuyển chủ. Đăng xuất / gỡ app / mã hết hạn thì xoá. Thông báo chỉ gửi khi máy chủ có cấu hình Firebase.
create table if not exists push_devices (
    id          bigserial primary key,
    user_id     int not null references users(id) on delete cascade,
    token       text not null unique,
    platform    text not null check (platform in ('android', 'ios')),
    app_version text,
    device_name text,
    created_at  timestamptz not null default now(),
    last_seen   timestamptz not null default now()
);
create index if not exists ix_push_devices_user on push_devices(user_id);
