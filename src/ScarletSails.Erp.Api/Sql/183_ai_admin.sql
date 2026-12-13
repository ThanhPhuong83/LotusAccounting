-- 183: quản trị AI — nhà cung cấp theo đơn vị (khoá mã hoá), hạn mức token theo tháng cho từng người dùng, nhật ký sử dụng, quyền AI theo vai trò.
create table if not exists ai_settings (
    id                     int         primary key default 1 check (id = 1),
    enabled                boolean     not null default true,                          -- tắt = mọi chức năng AI ngừng (kể cả khi đã cấu hình)
    default_monthly_tokens bigint      not null default 0 check (default_monthly_tokens >= 0),   -- 0 = không giới hạn (như trước 183)
    updated_at             timestamptz,
    updated_by             int
);
insert into ai_settings(id) values (1) on conflict (id) do nothing;

-- Nhà cung cấp: company_id null = mặc định toàn hệ thống; dòng của đơn vị (đang dùng) ưu tiên hơn; không có dòng nào thì theo cấu hình máy chủ (Assistant:*).
create table if not exists ai_providers (
    id                 serial       primary key,
    company_id         int          references companies(id) on delete cascade,
    kind               varchar(20)  not null check (kind in ('anthropic', 'openai')),   -- Claude Messages API / chuẩn OpenAI chat completions
    model              varchar(100) not null,
    endpoint           varchar(500),                -- anthropic: địa chỉ gốc (trống = api.anthropic.com); openai: địa chỉ đầy đủ …/chat/completions
    api_key_enc        text,                        -- Data Protection; không trả về giao diện
    effort             varchar(10)  check (effort in ('low', 'medium', 'high')),        -- chỉ Claude; null = không gửi
    max_output_tokens  int          not null default 16000 check (max_output_tokens between 256 and 64000),
    is_active          boolean      not null default true,
    note               varchar(300),
    updated_at         timestamptz  not null default now(),
    updated_by         int
);
create unique index if not exists ux_ai_providers_company on ai_providers (coalesce(company_id, 0));

-- Hạn mức theo người dùng: monthly_tokens null = theo mặc định; 0 = không giới hạn; enabled = false chặn dùng AI.
create table if not exists ai_user_quotas (
    user_id         int          primary key references users(id) on delete cascade,
    monthly_tokens  bigint       check (monthly_tokens >= 0),
    enabled         boolean      not null default true,
    updated_at      timestamptz  not null default now(),
    updated_by      int
);

-- Nhật ký mỗi lần gọi AI (kể cả bị chặn / lỗi). Token = đầu vào + đầu ra.
create table if not exists ai_usage (
    id               bigserial    primary key,
    at               timestamptz  not null default now(),
    company_id       int          references companies(id) on delete set null,
    user_id          int          references users(id) on delete set null,
    feature          varchar(20)  not null check (feature in ('chat', 'insights', 'test')),
    provider_kind    varchar(20),
    provider_source  varchar(10),                   -- company | system | config
    model            varchar(100),
    input_tokens     bigint       not null default 0,
    output_tokens    bigint       not null default 0,
    status           varchar(10)  not null check (status in ('ok', 'error', 'quota', 'disabled')),
    error            varchar(500),
    duration_ms      int,
    conversation_id  bigint
);
create index if not exists ix_ai_usage_at on ai_usage (at);
create index if not exists ix_ai_usage_user_at on ai_usage (user_id, at);

-- Quyền mới: ai.insights (gửi số liệu tổng hợp cho AI viết nhận xét — trước đây đi cùng ai.use), ai.admin (quản trị AI).
-- Giữ nguyên quyền đang có: vai trò có ai.use được thêm ai.insights; vai trò có sys.admin được thêm ai.admin.
update roles set permissions = array_append(permissions, 'ai.insights') where 'ai.use' = any(permissions) and not ('ai.insights' = any(permissions));
update roles set permissions = array_append(permissions, 'ai.admin') where 'sys.admin' = any(permissions) and not ('ai.admin' = any(permissions));
