-- 253: nhật ký dùng AI thêm chức năng "agent" (agent tự động hỏi AI bằng hạn mức của người chịu quyền).
alter table ai_usage drop constraint ai_usage_feature_check;
alter table ai_usage add constraint ai_usage_feature_check check (feature in ('chat', 'insights', 'test', 'errors', 'help', 'scan', 'agent'));
