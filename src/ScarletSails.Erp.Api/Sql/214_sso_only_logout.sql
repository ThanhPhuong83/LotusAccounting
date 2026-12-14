-- 214: SSO bắt buộc + đăng xuất khỏi nhà cung cấp.
--   login_policy.sso_only: tài khoản đã gắn SSO (sso_links) với nhà cung cấp đang bật thì không đăng nhập bằng mật khẩu ERP / LDAP.
--   login_policy.sso_only_admins: áp cả cho quản trị hệ thống (mặc định không — giữ lối vào khẩn cấp khi nhà cung cấp gặp sự cố).
--   sso_providers.end_session: đăng xuất ERP chuyển tiếp sang trang đăng xuất của nhà cung cấp (OpenID end_session_endpoint) nếu nhà cung cấp hỗ trợ.
--   login_sessions.sso_provider_id: phiên đăng nhập bằng nhà cung cấp nào.
alter table login_policy
    add column sso_only        boolean not null default false,
    add column sso_only_admins boolean not null default false;

alter table sso_providers add column end_session boolean not null default false;

alter table login_sessions add column sso_provider_id int references sso_providers(id) on delete set null;

alter table login_failures drop constraint if exists login_failures_reason_check;
alter table login_failures add constraint login_failures_reason_check
    check (reason in ('unknown', 'password', 'locked', 'disabled', 'mfa', 'ip', 'ldap_unlinked', 'ldap_disabled', 'ldap_down', 'sso_unlinked', 'sso_error', 'sso_only'));
