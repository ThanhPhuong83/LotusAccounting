-- 252: agent tự động. Khung chung (bật / mức tự động / người chịu quyền / lịch chạy / nhật ký / việc chờ người xử lý) và agent Lấy hoá đơn từ hộp thư.
create table agent_settings (
    company_id       int         not null references companies(id) on delete cascade,
    agent            varchar(30) not null,
    enabled          boolean     not null default false,
    -- suggest: chỉ gợi ý; draft: lập nháp; auto: tự làm khi đủ điều kiện.
    mode             varchar(10) not null default 'draft' check (mode in ('suggest', 'draft', 'auto')),
    -- Agent làm việc bằng quyền hiện tại của người này; mất quyền thì agent tự dừng.
    run_as           int         references users(id) on delete set null,
    interval_minutes int         not null default 30 check (interval_minutes between 5 and 10080),
    config           jsonb       not null default '{}'::jsonb,
    next_run_at      timestamptz,
    last_run_at      timestamptz,
    last_status      varchar(10),
    last_message     varchar(2000),
    updated_by       int         references users(id) on delete set null,
    updated_at       timestamptz not null default now(),
    primary key (company_id, agent)
);
create index ix_agent_settings_due on agent_settings (next_run_at) where enabled;

create table agent_runs (
    id          bigserial primary key,
    company_id  int           not null references companies(id) on delete cascade,
    agent       varchar(30)   not null,
    trigger     varchar(10)   not null check (trigger in ('schedule', 'manual')),
    user_id     int           references users(id) on delete set null,
    run_as      int           references users(id) on delete set null,
    started_at  timestamptz   not null default now(),
    finished_at timestamptz,
    status      varchar(10)   not null default 'running' check (status in ('running', 'ok', 'error', 'stopped')),
    found       int           not null default 0,
    done        int           not null default 0,
    waiting     int           not null default 0,
    errors      int           not null default 0,
    message     varchar(2000)
);
create index ix_agent_runs_company on agent_runs (company_id, agent, id desc);

-- Việc agent để lại cho người: đề xuất chờ duyệt, việc agent không tự làm được. item_key: một việc một dòng, chạy lại không sinh trùng, đã bỏ qua thì không hiện lại.
create table agent_items (
    id         bigserial primary key,
    company_id int           not null references companies(id) on delete cascade,
    agent      varchar(30)   not null,
    run_id     bigint        references agent_runs(id) on delete set null,
    kind       varchar(30)   not null,
    item_key   varchar(200)  not null,
    level      varchar(10)   not null default 'info' check (level in ('info', 'warn', 'high')),
    title      varchar(500)  not null,
    detail     varchar(4000),
    amount     numeric(20, 2),
    route      varchar(60),
    payload    jsonb         not null default '{}'::jsonb,
    status     varchar(10)   not null default 'open' check (status in ('open', 'done', 'dismissed')),
    result     varchar(1000),
    voucher_id bigint        references vouchers(id) on delete set null,
    created_at timestamptz   not null default now(),
    updated_at timestamptz   not null default now(),
    decided_by int           references users(id) on delete set null,
    decided_at timestamptz,
    unique (company_id, agent, item_key)
);
create index ix_agent_items_open on agent_items (company_id, agent, id desc) where status = 'open';

-- Hộp thư nhận hoá đơn. secret_enc: mật khẩu ứng dụng hoặc khoá bí mật ứng dụng Microsoft 365, mã hoá bằng khoá máy chủ.
create table agent_mailboxes (
    id           serial primary key,
    company_id   int          not null references companies(id) on delete cascade,
    name         varchar(100) not null,
    auth         varchar(10)  not null default 'password' check (auth in ('password', 'microsoft')),
    host         varchar(200) not null,
    port         int          not null default 993 check (port between 1 and 65535),
    use_tls      boolean      not null default true,
    username     varchar(200) not null,
    secret_enc   text,
    tenant_id    varchar(100),
    client_id    varchar(100),
    folder       varchar(200) not null default 'INBOX',
    -- Sau khi đọc: keep giữ nguyên, seen đánh dấu đã đọc, move chuyển sang move_to.
    after_read   varchar(10)  not null default 'keep' check (after_read in ('keep', 'seen', 'move')),
    move_to      varchar(200),
    since        date         not null,
    is_active    boolean      not null default true,
    uid_validity bigint,
    last_uid     bigint       not null default 0,
    last_read_at timestamptz,
    last_error   varchar(1000),
    created_at   timestamptz  not null default now(),
    unique (company_id, username, host, folder)
);

-- Thư đã đọc: chỉ giữ người gửi, tiêu đề, kết quả — không lưu nội dung thư.
create table agent_mails (
    id          bigserial primary key,
    company_id  int          not null references companies(id) on delete cascade,
    mailbox_id  int          not null references agent_mailboxes(id) on delete cascade,
    message_key varchar(300) not null,
    sender      varchar(300),
    subject     varchar(500),
    received_at timestamptz,
    status      varchar(12)  not null check (status in ('invoice', 'duplicate', 'link', 'pdf_only', 'other', 'error')),
    added       int          not null default 0,
    detail      varchar(1000),
    links       text[]       not null default '{}',
    read_at     timestamptz  not null default now(),
    unique (mailbox_id, message_key)
);
create index ix_agent_mails_company on agent_mails (company_id, id desc);

-- Bản thể hiện PDF và tệp khác đi cùng hoá đơn trong hộp hoá đơn đầu vào (XML gốc nằm ở input_invoices.xml).
create table input_invoice_files (
    id               bigserial primary key,
    company_id       int          not null references companies(id) on delete cascade,
    input_invoice_id bigint       not null references input_invoices(id) on delete cascade,
    file_name        varchar(255) not null,
    content_type     varchar(100) not null,
    size_bytes       int          not null,
    sha256           varchar(64)  not null,
    content          bytea        not null,
    created_at       timestamptz  not null default now(),
    unique (input_invoice_id, sha256)
);

alter table input_invoices drop constraint input_invoices_source_check;
alter table input_invoices add constraint input_invoices_source_check check (source in ('upload', 'xml-import', 'email'));
