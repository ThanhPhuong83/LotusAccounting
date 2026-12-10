-- 086: Nơi lưu nội dung tệp đính kèm — 'db' (bảng attachment_data, như trước) hoặc 'disk' (thư mục trên máy chủ: Attachments__Store=disk,
-- Attachments__Path; đường dẫn {đơn vị}/{2 ký tự đầu SHA-256}/{SHA-256}). Tệp lưu ra thư mục thì không có dòng attachment_data.
alter table attachments add column storage varchar(8) not null default 'db' check (storage in ('db', 'disk'));
create index ix_attachments_storage_db on attachments (id) where storage = 'db';
