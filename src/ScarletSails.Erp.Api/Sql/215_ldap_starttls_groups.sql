-- 215: LDAP StartTLS + chứng chỉ CA nội bộ + nhóm thư mục → vai trò ERP.
--   start_tls: kết nối cổng thường (389) rồi nâng lên TLS trước khi gửi mật khẩu (không dùng cùng LDAPS).
--   ca_cert_pem: chứng chỉ CA nội bộ (PEM) tin cậy thêm khi kiểm chứng chỉ máy chủ thư mục (AD CS nội bộ); tên máy chủ vẫn phải khớp chứng chỉ.
--   group_attr: thuộc tính nhóm của người dùng (null = memberOf). sync_role: mỗi lần đăng nhập LDAP / đồng bộ, đặt vai trò ERP theo nhóm khớp đầu tiên
--   (thứ tự nhỏ trước); không khớp nhóm nào → giữ vai trò hiện có.
alter table ldap_settings
    add column start_tls   boolean not null default false,
    add column ca_cert_pem text,
    add column group_attr  varchar(80),
    add column sync_role   boolean not null default false,
    add constraint ldap_settings_tls_check check (not (use_ssl and start_tls));

create table ldap_group_roles (
    id          serial       primary key,
    group_dn    varchar(500) not null,
    role_id     int          not null references roles(id) on delete cascade,
    priority    int          not null default 0,
    note        varchar(200),
    updated_at  timestamptz  not null default now(),
    updated_by  int references users(id) on delete set null
);
create unique index ux_ldap_group_roles_dn on ldap_group_roles (lower(group_dn));

create trigger trg_change_log after insert or update or delete on ldap_group_roles
    for each row execute function erp_change_log('id', '', '');
