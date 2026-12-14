-- 218: Trợ lý AI lập chứng từ nháp (Agent) — duyệt từng thao tác, quyền ghi theo vai trò.
--   ai_agent_settings: theo đơn vị, mặc định TẮT. Loại thao tác được phép (hiện: voucher_draft — phiếu thu / chi / báo có / báo nợ / phiếu kế toán ở trạng thái nháp),
--     loại chứng từ được phép, số tiền tối đa mỗi đề xuất (trống = không giới hạn), số giờ đề xuất chờ duyệt còn hiệu lực.
--   ai_actions: mỗi thao tác ghi mô hình đề xuất là một dòng chờ duyệt. Mô hình KHÔNG ghi gì vào sổ sách; người hỏi xem đủ nội dung rồi bấm Duyệt
--     → máy chủ kiểm lại quyền (ai.agent + quyền nghiệp vụ, phạm vi dữ liệu) tại thời điểm duyệt và lập chứng từ nháp bằng chính tài khoản đó; Từ chối → không làm gì.
--   Quyền mới ai.agent (không tự cấp cho vai trò nào — quản trị cấp ở Quản trị AI › Quyền theo vai trò).
create table if not exists ai_agent_settings (
    company_id      int          primary key references companies(id) on delete cascade,
    enabled         boolean      not null default false,
    actions         text[]       not null default '{voucher_draft}',
    voucher_types   text[]       not null default '{PT,PC,BC,BN,PK}',
    max_amount      numeric(18,2) check (max_amount is null or max_amount > 0),
    pending_hours   int          not null default 24 check (pending_hours between 1 and 720),
    updated_at      timestamptz,
    updated_by      int references users(id) on delete set null
);

create trigger trg_change_log after insert or update or delete on ai_agent_settings
    for each row execute function erp_change_log('company_id', '', '');

create table if not exists ai_actions (
    id              bigserial    primary key,
    company_id      int          not null references companies(id) on delete cascade,
    user_id         int          not null references users(id) on delete cascade,
    conversation_id bigint       references ai_conversations(id) on delete set null,
    tool_use_id     varchar(100),
    kind            varchar(40)  not null check (kind in ('voucher_draft')),
    payload         jsonb        not null,
    summary         text         not null,
    amount          numeric(18,2),
    status          varchar(20)  not null default 'pending' check (status in ('pending', 'running', 'done', 'rejected', 'failed', 'expired')),
    created_at      timestamptz  not null default now(),
    expires_at      timestamptz  not null,
    decided_at      timestamptz,
    decided_by      int references users(id) on delete set null,
    result_id       bigint,
    result_no       varchar(40),
    error           text
);
create index if not exists ix_ai_actions_user on ai_actions(user_id, status, created_at desc);
create index if not exists ix_ai_actions_company on ai_actions(company_id, created_at desc);
create index if not exists ix_ai_actions_conv on ai_actions(conversation_id);
