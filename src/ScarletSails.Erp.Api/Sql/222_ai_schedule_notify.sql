-- 222: Báo kết quả lịch hỏi trợ lý qua email cho chính người đặt lịch (thư của đơn vị — Hệ thống › Cấu hình thư điện tử).
--   notify: none = không gửi; actions = chỉ khi lần chạy có đề xuất chờ duyệt (mặc định); always = mỗi lần chạy.
--   last_mail: kết quả gửi thư lần chạy gần nhất (đã gửi tới … / lý do không gửi được). Thư gửi ghi mail_log (kind 'ai-schedule').
alter table ai_schedules add column if not exists notify varchar(10) not null default 'actions' check (notify in ('none', 'actions', 'always'));
alter table ai_schedules add column if not exists last_mail text;
