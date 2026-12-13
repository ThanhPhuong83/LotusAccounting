-- 187: Trợ lý trả lời dạng luồng (SSE) + nút Dừng.
-- Lượt hỏi người dùng bấm Dừng giữa chừng ghi nhật ký trạng thái 'cancelled' (token đã biết vẫn tính vào hạn mức).
alter table ai_usage drop constraint if exists ai_usage_status_check;
alter table ai_usage add constraint ai_usage_status_check check (status in ('ok', 'error', 'quota', 'disabled', 'blocked', 'cancelled'));
