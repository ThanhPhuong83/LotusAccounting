-- 196: Lựa chọn cột của báo cáo phân tích (động cơ báo cáo chung) theo tài khoản — cột ẩn + thứ tự cột đã đổi, dùng chung mọi đơn vị của người đó
-- (khai báo báo cáo giống nhau giữa các đơn vị). Không có dòng = cột theo khai báo. Trước đây lưu trên máy (localStorage) — web tự chuyển lên lần đầu.

create table report_column_prefs (
    user_id     int          not null references users(id) on delete cascade,
    report_code varchar(80)  not null,
    hidden      text[]       not null default '{}',
    col_order   text[]       not null default '{}',
    updated_at  timestamptz  not null default now(),
    primary key (user_id, report_code)
);
