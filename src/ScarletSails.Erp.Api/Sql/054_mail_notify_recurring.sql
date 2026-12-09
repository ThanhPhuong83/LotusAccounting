-- Gửi email khi chứng từ định kỳ không tự lập được (cho người lưu mẫu; người đó không nhận được thì quản trị đơn vị). Mặc định bật.
alter table mail_settings add column notify_recurring boolean not null default true;
