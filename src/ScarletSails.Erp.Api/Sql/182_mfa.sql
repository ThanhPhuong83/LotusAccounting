-- 182: xác thực 2 lớp khi đăng nhập — mã từ ứng dụng xác thực (TOTP, RFC 6238) hoặc mã gửi qua email, mã khôi phục dùng một lần;
-- chính sách bật theo: tắt / người dùng tự chọn / theo vai trò / tất cả; ghi nhớ thiết bị tin cậy N ngày.
alter table login_policy
    add column if not exists mfa_mode            varchar(10) not null default 'off' check (mfa_mode in ('off', 'optional', 'roles', 'all')),
    add column if not exists mfa_role_ids        int[]       not null default '{}',            -- mfa_mode = roles: vai trò bắt buộc
    add column if not exists mfa_admins          boolean     not null default true,            -- mfa_mode = roles: tài khoản quản trị (is_admin) bắt buộc
    add column if not exists mfa_allow_totp      boolean     not null default true,
    add column if not exists mfa_allow_email     boolean     not null default true,
    add column if not exists mfa_trusted_days    int         not null default 30 check (mfa_trusted_days between 0 and 365),  -- 0 = không ghi nhớ thiết bị
    add column if not exists mfa_mail_company_id int         references companies(id) on delete set null;                     -- cấu hình thư dùng gửi mã email

-- Cài đặt 2 lớp của tài khoản. Bí mật TOTP mã hoá (Data Protection); mã khôi phục lưu SHA-256.
create table if not exists user_mfa (
    user_id            int          primary key references users(id) on delete cascade,
    totp_secret_enc    text,
    totp_enabled_at    timestamptz,
    pending_secret_enc text,                         -- đang cài, chờ xác nhận mã đầu tiên
    pending_at         timestamptz,
    last_step          bigint       not null default 0,   -- bước thời gian TOTP đã dùng gần nhất (chống dùng lại mã)
    recovery_hashes    text[]       not null default '{}',
    updated_at         timestamptz  not null default now()
);

-- Thử thách đăng nhập: mật khẩu đúng, chờ mã lớp 2. Chỉ lưu băm của mã thử thách / mã email.
create table if not exists mfa_challenges (
    id                 bigserial    primary key,
    token_hash         varchar(64)  not null unique,
    user_id            int          not null references users(id) on delete cascade,
    created_at         timestamptz  not null default now(),
    expires_at         timestamptz  not null,
    attempts           int          not null default 0,
    email_code_hash    varchar(64),
    email_expires_at   timestamptz,
    email_sends        int          not null default 0,
    email_last_sent_at timestamptz,
    pending_secret_enc text,                         -- bắt buộc 2 lớp nhưng chưa cài: bí mật tạm cài ngay ở bước đăng nhập
    used_at            timestamptz,
    ip                 varchar(64),
    user_agent         varchar(400)
);
create index if not exists ix_mfa_challenges_user on mfa_challenges(user_id);

-- Thiết bị tin cậy: bỏ qua lớp 2 trong mfa_trusted_days. Trình duyệt giữ mã, máy chủ lưu băm.
create table if not exists mfa_trusted_devices (
    id                 bigserial    primary key,
    token_hash         varchar(64)  not null unique,
    user_id            int          not null references users(id) on delete cascade,
    created_at         timestamptz  not null default now(),
    expires_at         timestamptz  not null,
    last_used_at       timestamptz,
    ip                 varchar(64),
    user_agent         varchar(400),
    revoked_at         timestamptz
);
create index if not exists ix_mfa_trusted_devices_user on mfa_trusted_devices(user_id);

-- Phương thức đăng nhập của phiên: thêm các cách qua lớp 2.
comment on column login_sessions.method is 'password | mfa-totp | mfa-email | mfa-recovery | mfa-enroll | trusted-device';

-- Nhập sai mã lớp 2 ghi vào nhật ký đăng nhập sai (và cộng vào số lần sai liên tiếp của tài khoản).
alter table login_failures drop constraint if exists login_failures_reason_check;
alter table login_failures add constraint login_failures_reason_check check (reason in ('unknown', 'password', 'locked', 'disabled', 'mfa'));
