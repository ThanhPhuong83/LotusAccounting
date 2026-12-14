-- CRM: chiến dịch email / SMS quảng cáo và đồng ý nhận quảng cáo (232). Căn cứ mặc định: Nghị định 91/2020/NĐ-CP (Điều 11, 13, 15, 16, 18, 19, 20) —
-- các ngưỡng để thành tham số đơn vị (quản trị sửa khi văn bản thay thế có hiệu lực); dữ liệu đồng ý / từ chối lưu kèm lịch sử (Điều 11 khoản 7: tối thiểu 01 năm).
create table if not exists crm_marketing_settings (
    company_id        int          primary key references companies(id) on delete cascade,
    label             varchar(10)  not null default '[QC]' check (label in ('[QC]', '[AD]')),
    sms_from_hour     int          not null default 7 check (sms_from_hour between 0 and 23),
    sms_to_hour       int          not null default 22 check (sms_to_hour between 1 and 24),
    max_sms_per_day   int          not null default 3 check (max_sms_per_day between 1 and 100),
    max_email_per_day int          not null default 3 check (max_email_per_day between 1 and 100),
    sender_name       varchar(200),
    sender_phone      varchar(30),
    sender_email      varchar(200),
    sender_address    varchar(300),
    sender_website    varchar(200),
    sms_optout_text   varchar(160),
    legal_basis       varchar(300) not null default 'Nghị định 91/2020/NĐ-CP (Điều 11, 13, 15, 16, 18, 19, 20)',
    updated_by        int          references users(id) on delete set null,
    updated_at        timestamptz  not null default now(),
    check (sms_from_hour < sms_to_hour)
);

-- Trạng thái hiện tại theo kênh + địa chỉ (email chữ thường / số di động dạng 0xxxxxxxxx).
create table if not exists crm_consents (
    id          bigserial primary key,
    company_id  int          not null references companies(id) on delete cascade,
    channel     varchar(10)  not null check (channel in ('email', 'sms')),
    address     varchar(200) not null,
    status      varchar(10)  not null check (status in ('opt_in', 'opt_out')),
    method      varchar(20)  not null,
    evidence    varchar(500),
    partner_id  int          references partners(id) on delete set null,
    contact_id  int          references crm_contacts(id) on delete set null,
    lead_id     int          references crm_leads(id) on delete set null,
    updated_by  int          references users(id) on delete set null,
    updated_at  timestamptz  not null default now(),
    unique (company_id, channel, address)
);
create index if not exists ix_crm_consents_partner on crm_consents(partner_id);

-- Lịch sử đăng ký / từ chối (không sửa, không xoá theo đơn vị — Điều 11 khoản 7).
create table if not exists crm_consent_events (
    id          bigserial primary key,
    company_id  int          not null references companies(id) on delete cascade,
    channel     varchar(10)  not null,
    address     varchar(200) not null,
    status      varchar(10)  not null,
    method      varchar(20)  not null,
    evidence    varchar(500),
    source      varchar(20)  not null check (source in ('user', 'unsubscribe', 'import')),
    campaign_id int,
    user_id     int          references users(id) on delete set null,
    at          timestamptz  not null default now()
);
create index if not exists ix_crm_consent_events_addr on crm_consent_events(company_id, channel, address, at);

create table if not exists crm_campaigns (
    id          serial primary key,
    company_id  int          not null references companies(id) on delete cascade,
    code        varchar(30)  not null,
    name        varchar(200) not null,
    channel     varchar(10)  not null check (channel in ('email', 'sms')),
    subject     varchar(200),
    body        text         not null,
    audience    jsonb        not null default '{}',
    status      varchar(12)  not null default 'draft' check (status in ('draft', 'sending', 'paused', 'done', 'cancelled')),
    last_error  varchar(500),
    started_at  timestamptz,
    finished_at timestamptz,
    created_by  int          references users(id) on delete set null,
    created_at  timestamptz  not null default now(),
    updated_at  timestamptz  not null default now(),
    unique (company_id, code)
);

create table if not exists crm_campaign_recipients (
    id          bigserial primary key,
    campaign_id int          not null references crm_campaigns(id) on delete cascade,
    address     varchar(200) not null,
    name        varchar(200),
    partner_id  int          references partners(id) on delete set null,
    contact_id  int          references crm_contacts(id) on delete set null,
    lead_id     int          references crm_leads(id) on delete set null,
    status      varchar(10)  not null default 'pending' check (status in ('pending', 'sent', 'failed', 'skipped')),
    reason      varchar(300),
    token       uuid         not null default gen_random_uuid() unique,
    sent_at     timestamptz,
    unique (campaign_id, address)
);
create index if not exists ix_crm_campaign_recipients_sent on crm_campaign_recipients(address, sent_at) where status = 'sent';

create trigger trg_change_log after insert or update or delete on crm_marketing_settings
    for each row execute function erp_change_log('company_id', '', '');
create trigger trg_change_log after insert or update or delete on crm_consents
    for each row execute function erp_change_log('id', '', '');
create trigger trg_change_log after insert or update or delete on crm_campaigns
    for each row execute function erp_change_log('id', '', '');
