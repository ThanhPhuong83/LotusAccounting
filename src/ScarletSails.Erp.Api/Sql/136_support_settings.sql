-- 136: thông tin hỗ trợ dùng chung toàn hệ thống (một dòng): hotline, giờ hỗ trợ, địa chỉ trang hướng dẫn sử dụng — hiện ở thanh trạng thái (footer) và trang đăng nhập.
create table if not exists support_settings (
    id          int           primary key default 1 check (id = 1),
    hotline     varchar(30),
    hotline_note varchar(100),
    guide_url   varchar(500),
    guide_label varchar(100),
    updated_by  int,
    updated_at  timestamptz
);
