-- 186: cấu hình trợ lý AI (chung hệ thống + riêng từng đơn vị) và kho kiến thức.
-- Đơn vị: tên / lời chào / gợi ý riêng thay cho chung; hướng dẫn nối sau hướng dẫn chung; công cụ tắt = hợp của chung và riêng.
-- Tài liệu chung (company_id null) dùng cho mọi đơn vị, tài liệu riêng chỉ cho đơn vị đó; ghim = đưa vào chỉ dẫn hệ thống (giới hạn ký tự), còn lại tra bằng công cụ.

create table if not exists ai_assistant_settings (
    id serial primary key,
    company_id int references companies(id) on delete cascade,
    assistant_name varchar(60),
    greeting varchar(500),
    suggestions text[] not null default '{}',
    instructions text check (instructions is null or length(instructions) <= 8000),
    disabled_tools text[] not null default '{}',
    pinned_max_chars int not null default 12000 check (pinned_max_chars between 0 and 50000),
    updated_at timestamptz not null default now(),
    updated_by int references users(id) on delete set null,
    constraint ai_assistant_settings_company_uq unique nulls not distinct (company_id),
    constraint ai_assistant_settings_suggestions_ck check (cardinality(suggestions) <= 6)
);

create table if not exists ai_knowledge (
    id serial primary key,
    company_id int references companies(id) on delete cascade,
    title varchar(300) not null,
    content text not null check (length(content) between 1 and 200000),
    source_kind varchar(10) not null default 'text' check (source_kind in ('text', 'txt', 'md', 'docx', 'pdf')),
    file_name varchar(255),
    pinned boolean not null default false,
    is_active boolean not null default true,
    created_at timestamptz not null default now(),
    created_by int references users(id) on delete set null,
    updated_at timestamptz not null default now(),
    updated_by int references users(id) on delete set null
);
create index if not exists ai_knowledge_company_ix on ai_knowledge(company_id);
