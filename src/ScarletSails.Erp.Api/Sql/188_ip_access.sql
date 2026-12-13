-- 188: Giới hạn địa chỉ IP được dùng phần mềm (đợt Hệ thống — A4).
-- Danh sách dải chung (login_policy) + theo vai trò: miễn giới hạn hoặc thêm dải riêng (hợp với dải chung).
-- Kiểm khi đăng nhập (mọi cách: mật khẩu, 2 lớp, đổi mật khẩu bắt buộc, sau này LDAP / SSO) và mỗi yêu cầu — ngoài dải thì kết thúc phiên (lý do 'ip').
-- Mặc định tắt. Khẩn cấp (quản trị tự khoá mình): đặt biến môi trường IpAccess__Disabled=true rồi khởi động lại API, hoặc
--   update login_policy set ip_enabled = false where id = 1;
alter table login_policy
    add column if not exists ip_enabled       boolean not null default false,
    add column if not exists ip_ranges        jsonb   not null default '[]'::jsonb,   -- [{ "range": "203.0.113.0/24", "note": "Văn phòng HN" }]
    add column if not exists ip_admins_exempt boolean not null default false;

alter table roles
    add column if not exists ip_exempt boolean not null default false,
    add column if not exists ip_ranges jsonb   not null default '[]'::jsonb;

alter table login_sessions drop constraint if exists login_sessions_revoked_reason_check;
alter table login_sessions add constraint login_sessions_revoked_reason_check
    check (revoked_reason in ('admin', 'new-login', 'disabled', 'password-change', 'password-reset', 'idle', 'self', 'ip'));

alter table login_failures drop constraint if exists login_failures_reason_check;
alter table login_failures add constraint login_failures_reason_check check (reason in ('unknown', 'password', 'locked', 'disabled', 'mfa', 'ip'));
