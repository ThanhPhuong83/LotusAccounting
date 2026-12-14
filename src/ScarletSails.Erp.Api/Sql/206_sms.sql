-- 206: Kênh SMS / Zalo (ZNS) theo đơn vị. Nhà cung cấp: 'http' = cổng SMS bất kỳ gọi bằng HTTP POST (địa chỉ, tiêu đề xác thực, mẫu thân JSON khai ở đây —
-- không gắn cứng hãng nào), 'zalo_zns' = Zalo Notification Service (mẫu tin do Zalo duyệt, khai mã mẫu). Khoá / token chỉ đọc từ biến môi trường (token_env), không lưu CSDL.
-- Nhắc nợ quá hạn qua tin nhắn: tự động trong lượt nhắc nợ, chỉ trong khung giờ gửi, giới hạn số tin mỗi ngày.
create table sms_settings (
    company_id      int primary key references companies(id) on delete cascade,
    enabled         boolean      not null default false,
    provider        varchar(10)  not null default 'http' check (provider in ('http', 'zalo_zns')),
    endpoint        varchar(500),
    token_env       varchar(100),
    auth_header     varchar(60)  not null default 'Authorization',
    auth_scheme     varchar(20)  not null default 'Bearer',
    sender          varchar(30),
    phone_format    varchar(2)   not null default '84' check (phone_format in ('0', '84')),
    body_template   text,
    zns_debt_template varchar(40),
    send_from_hour  int          not null default 8 check (send_from_hour between 0 and 23),
    send_to_hour    int          not null default 20 check (send_to_hour between 1 and 24),
    daily_limit     int          not null default 200 check (daily_limit between 1 and 100000),
    remind_debt     boolean      not null default false,
    remind_debt_days int         not null default 7 check (remind_debt_days between 1 and 90),
    debt_text       varchar(480),
    updated_at      timestamptz  not null default now(),
    check (send_from_hour < send_to_hour)
);

create table sms_log (
    id           bigserial primary key,
    company_id   int          not null references companies(id) on delete cascade,
    kind         varchar(20)  not null,
    provider     varchar(10)  not null,
    to_phone     varchar(20)  not null,
    partner_id   int references partners(id) on delete set null,
    body         text,
    status       varchar(10)  not null check (status in ('sent', 'failed', 'skipped')),
    provider_ref varchar(100),
    error        text,
    created_by   int references users(id) on delete set null,
    at           timestamptz  not null default now()
);
create index ix_sms_log on sms_log (company_id, at desc);
create index ix_sms_log_partner on sms_log (company_id, kind, partner_id, at desc) where status = 'sent';

create trigger trg_change_log after insert or update or delete on sms_settings
    for each row execute function erp_change_log('company_id', '', '');
