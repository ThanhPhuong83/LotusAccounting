-- 181: phiên đăng nhập — mỗi lần đăng nhập một phiên (sid trong token), kiểm phiên ở mọi yêu cầu: thu hồi được (quản trị, đăng nhập nơi khác,
-- khoá tài khoản, đổi mật khẩu), hết hạn khi không thao tác; lịch sử đăng nhập / đăng nhập sai; khoá tài khoản sau N lần sai liên tiếp.
create table if not exists login_policy (
    id              int          primary key default 1 check (id = 1),
    single_session  boolean      not null default true,                                            -- đăng nhập mới kết thúc các phiên khác của tài khoản
    session_hours   int          not null default 10 check (session_hours between 1 and 720),      -- thời hạn tối đa một phiên
    idle_minutes    int          not null default 0 check (idle_minutes between 0 and 1440),       -- 0 = không tự kết thúc khi không thao tác
    max_failed      int          not null default 5 check (max_failed between 3 and 20),           -- số lần sai liên tiếp thì khoá
    lock_minutes    int          not null default 10 check (lock_minutes between 0 and 10080),     -- 0 = khoá đến khi quản trị mở
    history_days    int          not null default 180 check (history_days between 30 and 3650),    -- giữ lịch sử phiên / đăng nhập sai
    updated_at      timestamptz,
    updated_by      int
);
insert into login_policy(id) values (1) on conflict (id) do nothing;

create table if not exists login_sessions (
    id              bigserial    primary key,
    sid             uuid         not null unique,
    user_id         int          not null references users(id) on delete cascade,
    method          varchar(20)  not null default 'password',
    login_at        timestamptz  not null default now(),
    last_seen_at    timestamptz  not null default now(),
    expires_at      timestamptz  not null,
    logout_at       timestamptz,
    revoked_at      timestamptz,
    revoked_reason  varchar(30)  check (revoked_reason in ('admin', 'new-login', 'disabled', 'password-change', 'password-reset', 'idle', 'self')),
    revoked_by      int,
    ip              varchar(64),
    user_agent      varchar(400)
);
create index if not exists ix_login_sessions_user on login_sessions (user_id, login_at desc);
create index if not exists ix_login_sessions_login_at on login_sessions (login_at);

create table if not exists login_failures (
    id              bigserial    primary key,
    at              timestamptz  not null default now(),
    username        varchar(100) not null,
    user_id         int          references users(id) on delete set null,
    reason          varchar(20)  not null check (reason in ('unknown', 'password', 'locked', 'disabled')),
    ip              varchar(64),
    user_agent      varchar(400)
);
create index if not exists ix_login_failures_at on login_failures (at);

alter table users
    add column if not exists failed_count int not null default 0,
    add column if not exists locked_at timestamptz,
    add column if not exists locked_until timestamptz;   -- null khi đang khoá = đến khi quản trị mở khoá
