-- 139: email hỗ trợ (hiện ở footer và trang đăng nhập, bấm để soạn thư).
alter table support_settings add column if not exists support_email varchar(150);
