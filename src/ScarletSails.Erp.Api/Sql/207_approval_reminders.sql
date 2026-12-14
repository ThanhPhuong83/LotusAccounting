-- 207: Nhắc duyệt quá hạn. Lần gửi duyệt đang chờ ở một cấp quá số giờ quy định (tính từ lúc tới cấp đó: gửi duyệt hoặc cấp trước duyệt xong) → thư nhắc
-- người duyệt cấp đó (kể cả người được uỷ quyền đang hiệu lực); nhắc lại sau mỗi số giờ, tối đa số lần; sau số lần nhắc quy định có thể báo lên người được chọn (một lần mỗi cấp).
-- Mọi ngưỡng do đơn vị đặt — phần mềm không tự định thời hạn duyệt. Chỉ gửi trong khung giờ (giờ Việt Nam), tuỳ chọn bỏ thứ Bảy / Chủ nhật.
create table approval_reminder_settings (
    company_id         int primary key references companies(id) on delete cascade,
    enabled            boolean     not null default false,
    overdue_hours      int         not null default 24 check (overdue_hours between 1 and 720),
    repeat_hours       int         not null default 24 check (repeat_hours between 1 and 720),
    max_reminders      int         not null default 3 check (max_reminders between 1 and 20),
    escalate           boolean     not null default false,
    escalate_after     int         not null default 2 check (escalate_after between 1 and 20),
    escalate_user_ids  int[]       not null default '{}',
    send_from_hour     int         not null default 8 check (send_from_hour between 0 and 23),
    send_to_hour       int         not null default 18 check (send_to_hour between 1 and 24),
    weekdays_only      boolean     not null default true,
    updated_at         timestamptz not null default now(),
    check (send_from_hour < send_to_hour),
    check (not escalate or cardinality(escalate_user_ids) > 0)
);

create table approval_reminder_log (
    id          bigserial primary key,
    company_id  int          not null references companies(id) on delete cascade,
    request_id  bigint       not null references approval_requests(id) on delete cascade,
    level       int          not null,
    kind        varchar(10)  not null check (kind in ('remind', 'escalate')),
    recipients  text,
    status      varchar(10)  not null check (status in ('sent', 'failed', 'skipped')),
    error       text,
    trigger     varchar(10)  not null default 'auto' check (trigger in ('auto', 'manual')),
    at          timestamptz  not null default now()
);
create index ix_approval_reminder_log_req on approval_reminder_log (request_id, level, kind);
create index ix_approval_reminder_log_company on approval_reminder_log (company_id, at desc);

create trigger trg_change_log after insert or update or delete on approval_reminder_settings
    for each row execute function erp_change_log('company_id', '', '');

-- Lúc lần gửi duyệt tới cấp đang chờ: lần gửi / duyệt gần nhất (cấp trước duyệt xong, kể cả tự qua cấp của người gửi).
create function approval_level_since(p_request bigint) returns timestamptz
language sql stable as $$
    select coalesce((select max(x.at) from approval_actions x where x.request_id = p_request and x.action in ('submit', 'approve')),
                    (select a.submitted_at from approval_requests a where a.id = p_request))
$$;
