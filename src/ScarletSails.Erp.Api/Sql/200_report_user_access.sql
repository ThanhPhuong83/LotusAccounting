-- 200: Trung tâm báo cáo — cấp báo cáo cho từng người dùng (ngoài vai trò). role_ids và user_ids cùng null = mọi vai trò có quyền cơ sở;
-- có một trong hai = chỉ người thuộc vai trò được cấp hoặc người được cấp riêng (vẫn cần quyền cơ sở của màn hình).
alter table report_settings add column if not exists user_ids int[];
