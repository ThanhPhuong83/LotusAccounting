-- 189: Đăng nhập bằng LDAP / Active Directory (đợt Hệ thống — A4).
-- Một cấu hình cho cả hệ thống. Người tìm thấy trên thư mục đăng nhập bằng mật khẩu công ty (bind LDAP); người không có trên thư mục (quản trị, tài khoản cục bộ)
-- dùng mật khẩu ERP như cũ. Chỉ khớp tài khoản ERP có sẵn (theo tên đăng nhập hoặc email) — không tự tạo. Xác thực 2 lớp theo chính sách ERP.
create table if not exists ldap_settings (
    id                    int          primary key check (id = 1),
    enabled               boolean      not null default false,
    host                  varchar(255),
    port                  int          not null default 389 check (port between 1 and 65535),
    use_ssl               boolean      not null default false,
    bind_dn               varchar(500),
    bind_password_enc     text,                                  -- Data Protection
    base_dn               varchar(500),
    user_filter           varchar(500),                          -- null = (&(objectClass=user)(sAMAccountName={0}))
    username_attr         varchar(80),                           -- null = sAMAccountName
    email_attr            varchar(80),                           -- null = mail
    match_by              varchar(10)  not null default 'username' check (match_by in ('username', 'email')),
    allow_local_fallback  boolean      not null default false,   -- máy chủ LDAP không trả lời → cho dùng mật khẩu ERP
    updated_at            timestamptz,
    updated_by            int          references users(id) on delete set null,
    last_sync_at          timestamptz
);
insert into ldap_settings(id) values (1) on conflict do nothing;

-- Xác thực 2 lớp sau bước 1 bằng LDAP: nhớ cách xác thực bước 1 (phiên ghi ldap-mfa-…; không bắt đổi mật khẩu ERP).
alter table mfa_challenges add column if not exists first_factor varchar(10) not null default 'password';

alter table login_failures drop constraint if exists login_failures_reason_check;
alter table login_failures add constraint login_failures_reason_check
    check (reason in ('unknown', 'password', 'locked', 'disabled', 'mfa', 'ip', 'ldap_unlinked', 'ldap_disabled', 'ldap_down'));

comment on column login_sessions.method is 'password | mfa-* | trusted-device | ldap | ldap-mfa-* | ldap-trusted-device';
