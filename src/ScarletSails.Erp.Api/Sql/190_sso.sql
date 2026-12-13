-- 190: Đăng nhập một lần (SSO) bằng OpenID Connect — Microsoft Entra ID (Microsoft 365), Google Workspace, nhà cung cấp OIDC khác (đợt Hệ thống — A4).
-- Luồng authorization code + PKCE; máy chủ đổi mã lấy id_token và kiểm chữ ký theo JWKS của nhà cung cấp. Chỉ khớp tài khoản ERP có sẵn (không tự tạo).
-- Tin xác thực 2 lớp của nhà cung cấp: đăng nhập SSO không hỏi lớp 2 của ERP. Giới hạn IP, tài khoản ngừng / khoá vẫn theo ERP.
create table if not exists sso_providers (
    id                 serial       primary key,
    kind               varchar(20)  not null check (kind in ('microsoft', 'google', 'oidc')),
    name               varchar(100) not null,                    -- chữ trên nút đăng nhập
    tenant             varchar(200),                             -- microsoft: Tenant ID / tên miền tenant (không nhận common / organizations)
    authority          varchar(400),                             -- oidc: địa chỉ có /.well-known/openid-configuration
    client_id          varchar(300) not null,
    client_secret_enc  text,                                     -- Data Protection
    scopes             varchar(300),                             -- null = openid email profile
    allowed_domains    varchar(500),                             -- tên miền email được phép, cách nhau dấu phẩy; null = mọi tên miền
    match_by           varchar(20)  not null default 'email' check (match_by in ('email', 'username', 'username-local')),
    enabled            boolean      not null default false,
    sort_order         int          not null default 0,
    updated_at         timestamptz,
    updated_by         int          references users(id) on delete set null,
    last_login_at      timestamptz
);

-- Gắn danh tính SSO (sub của nhà cung cấp) với tài khoản ERP ở lần đăng nhập đầu: lần sau nhận theo sub, không theo email —
-- email bị cấp lại cho người khác trên nhà cung cấp cũng không vào được tài khoản cũ. Quản trị gỡ gắn khi cần.
create table if not exists sso_links (
    provider_id    int          not null references sso_providers(id) on delete cascade,
    subject        varchar(255) not null,
    user_id        int          not null references users(id) on delete cascade,
    email          varchar(320),
    linked_at      timestamptz  not null default now(),
    last_login_at  timestamptz,
    primary key (provider_id, subject),
    unique (provider_id, user_id)
);

-- Mã dùng một lần chuyển kết quả từ trang quay về của nhà cung cấp sang trang web (không đặt token phiên trên địa chỉ trang).
-- Lỗi cũng đi qua mã này (không đưa câu báo lỗi lên địa chỉ trang).
create table if not exists sso_tickets (
    token_hash   varchar(64)  primary key,
    provider_id  int          references sso_providers(id) on delete cascade,
    user_id      int          references users(id) on delete cascade,
    error        varchar(500),
    expires_at   timestamptz  not null,
    consumed_at  timestamptz,
    ip           varchar(64),
    created_at   timestamptz  not null default now()
);

alter table login_failures drop constraint if exists login_failures_reason_check;
alter table login_failures add constraint login_failures_reason_check
    check (reason in ('unknown', 'password', 'locked', 'disabled', 'mfa', 'ip', 'ldap_unlinked', 'ldap_disabled', 'ldap_down', 'sso_unlinked', 'sso_error'));

comment on column login_sessions.method is 'password | mfa-* | trusted-device | ldap | ldap-mfa-* | ldap-trusted-device | sso';
