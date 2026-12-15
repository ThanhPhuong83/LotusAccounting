-- 239 (tính năng 241): Hộp chat hướng dẫn (nút chat nổi trên mọi màn) — nhật ký sử dụng AI có loại 'help'.
-- Hộp chat không lưu hội thoại; mỗi lượt hỏi AI vẫn ghi ai_usage để tính hạn mức token và xem ở Quản trị AI › Nhật ký.
alter table ai_usage drop constraint ai_usage_feature_check;
alter table ai_usage add constraint ai_usage_feature_check check (feature in ('chat', 'insights', 'test', 'errors', 'help'));
