-- 240 (tính năng 242): chuông thông báo — phần đã đọc của từng người dùng theo đơn vị.
--   Thông báo không lưu riêng: máy chủ gom từ dữ liệu nghiệp vụ (phê duyệt, góp ý, CRM, việc cần làm, cảnh báo vận hành) mỗi lần hỏi.
--   key: khoá thông báo (vd 'appr:12:1', 'todo:ar-overdue'); count: số lượng lúc đọc — số tăng lên thì thành chưa đọc.
--   Dòng có khoá không còn trong danh sách được xoá khi người dùng tải thông báo.
create table notification_reads (
    user_id    int          not null references users(id) on delete cascade,
    company_id int          not null references companies(id) on delete cascade,
    key        varchar(150) not null,
    count      int          not null default 1,
    read_at    timestamptz  not null default now(),
    primary key (user_id, company_id, key)
);
