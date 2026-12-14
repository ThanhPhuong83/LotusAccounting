-- 216: Đăng nhập bằng passkey (WebAuthn / FIDO2) — không mật khẩu, khoá riêng nằm trên thiết bị người dùng (vân tay / khuôn mặt / PIN).
--   passkey_settings: bật / tắt, RP ID (tên miền gắn passkey), địa chỉ trang web được phép (origin), tên hiển thị,
--     passkey có tính là đã qua xác thực 2 lớp không (bắt buộc xác minh người dùng trên thiết bị), số phút phiên còn "mới" để thêm passkey.
--   passkey_user_handles: mã ngẫu nhiên đại diện tài khoản trên thiết bị (không dùng id / tên đăng nhập — không lộ thông tin).
--   user_passkeys: khoá công khai (COSE), bộ đếm chữ ký (phát hiện thiết bị sao chép), tên do người dùng đặt.
--   passkey_challenges: thử thách dùng một lần (đăng ký / đăng nhập), hết hạn sau vài phút.
create table if not exists passkey_settings (
    id              int          primary key default 1 check (id = 1),
    enabled         boolean      not null default false,
    rp_id           varchar(253),
    rp_name         varchar(100),
    origins         text[]       not null default '{}',
    counts_as_mfa   boolean      not null default true,
    fresh_minutes   int          not null default 15 check (fresh_minutes between 1 and 1440),
    updated_at      timestamptz,
    updated_by      int references users(id) on delete set null,
    check (not enabled or (rp_id is not null and cardinality(origins) > 0))
);
insert into passkey_settings(id) values (1) on conflict do nothing;

create table if not exists passkey_user_handles (
    user_id     int     primary key references users(id) on delete cascade,
    handle      bytea   not null unique check (length(handle) between 16 and 64)
);

create table if not exists user_passkeys (
    id              bigserial    primary key,
    user_id         int          not null references users(id) on delete cascade,
    credential_id   bytea        not null unique check (length(credential_id) between 16 and 1023),
    public_key      bytea        not null,
    alg             int          not null,
    sign_count      bigint       not null default 0,
    transports      text[]       not null default '{}',
    aaguid          uuid,
    backup_eligible boolean      not null default false,
    backed_up       boolean      not null default false,
    name            varchar(100) not null,
    created_at      timestamptz  not null default now(),
    created_ip      varchar(64),
    last_used_at    timestamptz,
    last_ip         varchar(64)
);
create index if not exists ix_user_passkeys_user on user_passkeys (user_id);

create table if not exists passkey_challenges (
    id          bigserial    primary key,
    challenge   bytea        not null unique,
    kind        varchar(10)  not null check (kind in ('register', 'login')),
    user_id     int references users(id) on delete cascade,
    ip          varchar(64),
    created_at  timestamptz  not null default now(),
    expires_at  timestamptz  not null,
    used_at     timestamptz
);
create index if not exists ix_passkey_challenges_ip on passkey_challenges (ip, created_at);

alter table login_failures drop constraint if exists login_failures_reason_check;
alter table login_failures add constraint login_failures_reason_check
    check (reason in ('unknown', 'password', 'locked', 'disabled', 'mfa', 'ip', 'ldap_unlinked', 'ldap_disabled', 'ldap_down', 'sso_unlinked', 'sso_error', 'sso_only', 'passkey'));

alter table mfa_challenges alter column first_factor type varchar(20);

comment on column login_sessions.method is 'password | mfa-* | trusted-device | ldap | ldap-mfa-* | ldap-trusted-device | sso | passkey | passkey-mfa-* | passkey-trusted-device';

create trigger trg_change_log after insert or update or delete on passkey_settings
    for each row execute function erp_change_log('id', '', '');
