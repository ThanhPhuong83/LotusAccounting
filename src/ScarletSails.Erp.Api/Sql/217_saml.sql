-- 217: Đăng nhập một lần SAML 2.0 (phần mềm là SP): loại nhà cung cấp 'saml' dùng chung nút đăng nhập, liên kết tài khoản (sso_links),
--   mã dùng một lần (sso_tickets), SSO bắt buộc của 190 / 214.
--   saml_idp_entity_id / saml_sso_url / saml_cert_pem: Entity ID, địa chỉ nhận yêu cầu (HTTP-Redirect) và chứng chỉ ký của IdP (ghim — nhiều chứng chỉ khi IdP xoay vòng).
--   saml_email_attr: tên thuộc tính chứa email (trống = NameID dạng email / các thuộc tính email thông dụng).
--   saml_sp_entity_id: Entity ID của phần mềm khai ở IdP (trống = địa chỉ metadata của phần mềm).
--   saml_requests: yêu cầu đăng nhập đã gửi (ID = InResponseTo; dùng một lần, hết hạn 10 phút), gắn trình duyệt khi chạy https.
alter table sso_providers drop constraint if exists sso_providers_kind_check;
alter table sso_providers add constraint sso_providers_kind_check check (kind in ('microsoft', 'google', 'oidc', 'saml'));
alter table sso_providers
    add column saml_idp_entity_id varchar(400),
    add column saml_sso_url       varchar(1000),
    add column saml_cert_pem      text,
    add column saml_email_attr    varchar(200),
    add column saml_sp_entity_id  varchar(400);

create table if not exists saml_requests (
    id            varchar(64)  primary key,
    provider_id   int          not null references sso_providers(id) on delete cascade,
    binding_hash  char(64),
    ip            varchar(64),
    created_at    timestamptz  not null default now(),
    expires_at    timestamptz  not null,
    used_at       timestamptz
);
create index if not exists ix_saml_requests_ip on saml_requests (ip, created_at);
