-- 184: chính sách mật khẩu — độ dài, nhóm ký tự bắt buộc, hết hạn + nhắc trước, không dùng lại N mật khẩu gần nhất, chặn mật khẩu phổ biến,
-- bắt đổi mật khẩu ở lần đăng nhập đầu khi quản trị đặt. Mặc định giữ đúng quy tắc trước 184 (8 ký tự, có chữ và số, không hết hạn, không cấm dùng lại).
alter table login_policy
    add column if not exists pw_min_length      int     not null default 8 check (pw_min_length between 8 and 64),
    add column if not exists pw_require_letter  boolean not null default true,      -- có ít nhất một chữ cái (hoa hoặc thường)
    add column if not exists pw_require_upper   boolean not null default false,
    add column if not exists pw_require_lower   boolean not null default false,
    add column if not exists pw_require_digit   boolean not null default true,
    add column if not exists pw_require_special boolean not null default false,
    add column if not exists pw_expire_days     int     not null default 0 check (pw_expire_days between 0 and 365),   -- 0 = không hết hạn
    add column if not exists pw_remind_days     int     not null default 7 check (pw_remind_days between 1 and 60),    -- nhắc trước khi hết hạn
    add column if not exists pw_history         int     not null default 0 check (pw_history between 0 and 24),        -- 0 = không cấm dùng lại
    add column if not exists pw_block_common    boolean not null default false,     -- chặn mật khẩu phổ biến (danh sách đóng gói kèm phần mềm)
    add column if not exists pw_force_change    boolean not null default true;      -- mật khẩu do quản trị đặt: mặc định bắt đổi ở lần đăng nhập đầu

-- password_changed_at: mốc tính hết hạn; tài khoản có trước 184 tính từ lúc nâng cấp (không biết ngày đổi thật).
-- password_policy_ok: kết quả kiểm mật khẩu hiện tại với chính sách ở lần đăng nhập gần nhất (null = chưa kiểm) — chỉ để nhắc.
alter table users
    add column if not exists must_change_password boolean     not null default false,
    add column if not exists password_changed_at  timestamptz not null default now(),
    add column if not exists password_policy_ok   boolean;

-- Băm các mật khẩu đã dùng (để chặn dùng lại). Giữ tối đa 24 bản gần nhất mỗi tài khoản.
create table if not exists password_history (
    id            bigserial    primary key,
    user_id       int          not null references users(id) on delete cascade,
    password_hash varchar(500) not null,
    created_at    timestamptz  not null default now()
);
create index if not exists ix_password_history_user on password_history(user_id, id desc);

-- Bắt đổi mật khẩu khi đăng nhập: đã xác thực đủ (mật khẩu, lớp 2) nhưng chưa cấp phiên tới khi đặt mật khẩu mới. Chỉ lưu băm mã thử thách.
create table if not exists password_change_challenges (
    id          bigserial    primary key,
    token_hash  varchar(64)  not null unique,
    user_id     int          not null references users(id) on delete cascade,
    method      varchar(30)  not null,          -- cách đã xác thực (password, mfa-totp…), ghi vào phiên sau khi đổi
    trust_days  int          not null default 0, -- đã chọn tin cậy thiết bị ở bước lớp 2: tạo khi cấp phiên
    created_at  timestamptz  not null default now(),
    expires_at  timestamptz  not null,
    attempts    int          not null default 0,
    used_at     timestamptz,
    ip          varchar(64),
    user_agent  varchar(400)
);
create index if not exists ix_password_change_challenges_user on password_change_challenges(user_id);

