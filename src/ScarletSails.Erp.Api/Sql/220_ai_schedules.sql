-- 220: Lịch hỏi trợ lý AI (tác vụ trợ lý tự chạy theo lịch). Người dùng đặt câu hỏi cố định chạy hằng ngày / tuần / tháng (giờ Việt Nam);
--   tác vụ nền "ai-schedules" (mỗi phút) chạy lượt hỏi như khi chính người đó hỏi — bằng quyền HIỆN TẠI của người lập lịch, mỗi lần một hội thoại mới.
--   Thao tác ghi (nếu trợ lý được đề xuất) chỉ thành đề xuất chờ chính người đó duyệt — lịch KHÔNG BAO GIỜ tự duyệt.
--   Mất quyền / bị khoá / không còn vào đơn vị / bị giới hạn phạm vi dữ liệu → lịch tự tạm dừng. Quản trị bật theo đơn vị (mặc định tắt).
alter table ai_agent_settings add column if not exists schedules boolean not null default false;

create table if not exists ai_schedules (
    id                   serial       primary key,
    company_id           int          not null references companies(id) on delete cascade,
    user_id              int          not null references users(id) on delete cascade,
    name                 varchar(150) not null,
    prompt               text         not null check (length(prompt) between 1 and 2000),
    frequency            varchar(10)  not null check (frequency in ('daily', 'weekly', 'monthly')),
    weekday              smallint     check (weekday between 1 and 7),
    month_day            smallint     check (month_day between 1 and 28),
    hour                 smallint     not null check (hour between 0 and 23),
    active               boolean      not null default true,
    next_run_at          timestamptz,
    last_run_at          timestamptz,
    last_status          varchar(10)  check (last_status in ('ok', 'error', 'paused', 'busy')),
    last_error           text,
    last_conversation_id bigint       references ai_conversations(id) on delete set null,
    last_actions         int,
    created_at           timestamptz  not null default now(),
    updated_at           timestamptz,
    check ((frequency = 'weekly') = (weekday is not null)),
    check ((frequency = 'monthly') = (month_day is not null))
);
create index if not exists ix_ai_schedules_due on ai_schedules(next_run_at) where active;
create index if not exists ix_ai_schedules_user on ai_schedules(company_id, user_id);
-- Không gắn nhật ký thay đổi theo trường: mỗi lần chạy cập nhật next_run_at / last_* → nhiễu. Tạo / sửa / xoá lịch ghi nhật ký kiểm toán (như lịch gửi báo cáo 202).
