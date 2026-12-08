-- Đợt 4b: khung hoá đơn điện tử (chưa nối nhà cung cấp thật) + trợ lý AI tra cứu số liệu.

-- Cấu hình HĐĐT mỗi đơn vị. KHÔNG lưu mật khẩu: secret_env là TÊN biến môi trường trên máy chủ chứa mật khẩu/khoá.
create table einvoice_settings (
    company_id     int primary key references companies(id) on delete cascade,
    provider       varchar(30)  not null default 'none',      -- none | sandbox | (mã nhà cung cấp khi nối)
    environment    varchar(10)  not null default 'test' check (environment in ('test','production')),
    template_code  varchar(10)  not null default '1',         -- ký hiệu mẫu số: 1 = HĐ GTGT, 2 = HĐ bán hàng
    serial         varchar(10)  not null default 'C26TAA',    -- ký hiệu hoá đơn (C/K + năm + loại + 2 ký tự)
    api_url        varchar(300),
    username       varchar(150),
    secret_env     varchar(100),
    payment_method varchar(30)  not null default 'TM/CK',
    updated_by     int,
    updated_at     timestamptz  not null default now()
);

-- Mỗi hoá đơn bán hàng (HD) có tối đa một hoá đơn điện tử còn hiệu lực.
create table einvoices (
    id            bigserial primary key,
    company_id    int          not null references companies(id) on delete cascade,
    voucher_id    bigint       not null references vouchers(id) on delete restrict,
    status        varchar(12)  not null default 'draft'
                  check (status in ('draft','sent','issued','accepted','error','cancelled')),
    provider      varchar(30)  not null,
    environment   varchar(10)  not null,
    template_code varchar(10)  not null,
    serial        varchar(10)  not null,
    invoice_no    int,
    issue_date    date,
    lookup_code   varchar(60),
    tax_auth_code varchar(60),                 -- mã của cơ quan thuế (hoá đơn có mã)
    provider_ref  varchar(120),
    total_payment numeric(18,2) not null default 0,
    xml           text,
    xml_sha256    char(64),
    error         text,
    cancel_reason text,
    created_by    int,
    created_at    timestamptz  not null default now(),
    updated_at    timestamptz  not null default now()
);
create unique index ux_einvoices_live on einvoices(voucher_id) where status <> 'cancelled';
create unique index ux_einvoices_no on einvoices(company_id, template_code, serial, invoice_no) where invoice_no is not null;
create index ix_einvoices_company on einvoices(company_id, status);

create table einvoice_events (
    id          bigserial primary key,
    einvoice_id bigint       not null references einvoices(id) on delete cascade,
    action      varchar(20)  not null,
    status      varchar(12)  not null,
    message     text,
    user_id     int,
    created_at  timestamptz  not null default now()
);

-- Trợ lý AI: hội thoại theo người dùng + đơn vị. content = các khối nội dung gửi API giữ nguyên (kể cả khối suy nghĩ).
create table ai_conversations (
    id         bigserial primary key,
    company_id int          not null references companies(id) on delete cascade,
    user_id    int          not null,
    title      varchar(200) not null,
    created_at timestamptz  not null default now(),
    updated_at timestamptz  not null default now()
);
create index ix_ai_conv_user on ai_conversations(company_id, user_id, updated_at desc);

create table ai_messages (
    id              bigserial primary key,
    conversation_id bigint      not null references ai_conversations(id) on delete cascade,
    seq             int         not null,
    role            varchar(10) not null check (role in ('user','assistant')),
    content         jsonb       not null,      -- mảng khối nội dung theo định dạng Messages API
    display         text,                      -- chữ hiện cho người dùng (câu hỏi / câu trả lời cuối)
    tools           jsonb,                     -- các lần tra cứu của lượt trả lời (tên công cụ, tham số, tóm tắt)
    input_tokens    int,
    output_tokens   int,
    created_at      timestamptz not null default now(),
    unique (conversation_id, seq)
);
