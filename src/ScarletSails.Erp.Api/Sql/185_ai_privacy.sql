-- 185: bảo vệ dữ liệu khi dùng AI — che dữ liệu nhạy cảm trước khi gửi nhà cung cấp AI (chỉ che trong chữ, không đụng số liệu),
-- chặn câu hỏi chứa từ khoá nhạy cảm (danh sách sửa được), nhật ký số giá trị đã che / câu bị chặn.
-- Người dùng chọn (13/12/2026): mặc định bật cả 6 loại che; từ khoá chặn mặc định theo danh sách HRM, bỏ "số điện thoại", "email cá nhân".
create table if not exists ai_privacy (
    id                 int          primary key default 1 check (id = 1),
    mask_email         boolean      not null default true,
    mask_phone         boolean      not null default true,
    mask_id_number     boolean      not null default true,    -- CCCD 12 số / CMND 9 số
    mask_bank_account  boolean      not null default true,
    mask_tax_code      boolean      not null default true,
    mask_partner_name  boolean      not null default true,    -- tên khách hàng / nhà cung cấp → [ĐT:mã], hiện lại tên thật cho người dùng
    blocked_keywords   text[]       not null default array['mật khẩu', 'password', 'token', 'api key', 'secret', 'connection string', 'cmnd', 'cccd',
                                                           'số căn cước', 'xuất toàn bộ', 'dump', 'select *', 'xóa dữ liệu', 'delete from', 'drop table'],
    updated_at         timestamptz  not null default now(),
    updated_by         int          references users(id) on delete set null
);
insert into ai_privacy(id) values (1) on conflict do nothing;

alter table ai_usage drop constraint if exists ai_usage_status_check;
alter table ai_usage add constraint ai_usage_status_check check (status in ('ok', 'error', 'quota', 'disabled', 'blocked'));
alter table ai_usage add column if not exists masked int not null default 0;   -- số giá trị đã che trong lượt gọi
