-- =====================================================================
-- 099_attachment_s3: tệp đính kèm lưu trên kho đối tượng S3 / tương thích S3 (Attachments__Store=s3) — attachments.storage = 's3'.
-- =====================================================================

alter table attachments drop constraint if exists attachments_storage_check;
alter table attachments add constraint attachments_storage_check check (storage in ('db', 'disk', 's3'));
