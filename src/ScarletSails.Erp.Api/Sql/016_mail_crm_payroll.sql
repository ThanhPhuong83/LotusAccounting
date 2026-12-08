-- =====================================================================
-- 016_mail_crm_payroll:
--  * Thư điện tử của đơn vị (SMTP): mật khẩu KHÔNG lưu trong CSDL — chỉ tên biến môi trường chứa mật khẩu (như HĐĐT).
--    Nhật ký gửi thư mail_log.
--  * CRM: nhắc việc quá hạn qua email — crm_activities.reminded_at (đã nhắc; đổi hạn thì nhắc lại).
--  * Lương: TK cho khoản khấu trừ khác theo bộ phận (mặc định 3388), kèm đối tượng nếu TK theo dõi đối tượng (vd 141).
-- =====================================================================

create table mail_settings (
    company_id      int primary key references companies(id) on delete cascade,
    enabled         boolean      not null default false,
    host            varchar(200),
    port            int          not null default 587 check (port between 1 and 65535),
    use_tls         boolean      not null default true,     -- STARTTLS
    username        varchar(150),
    password_env    varchar(100),
    from_address    varchar(150),
    from_name       varchar(150),
    remind_overdue  boolean      not null default true,
    updated_by      int,
    updated_at      timestamptz  not null default now()
);

create table mail_log (
    id          bigserial primary key,
    company_id  int          not null references companies(id) on delete cascade,
    kind        varchar(20)  not null,          -- test | crm-reminder
    to_address  varchar(150) not null,
    subject     varchar(300) not null,
    status      varchar(10)  not null check (status in ('sent', 'failed')),
    error       text,
    created_at  timestamptz  not null default now()
);
create index ix_mail_log_company on mail_log (company_id, created_at desc);

alter table crm_activities add column reminded_at timestamptz;

alter table payroll_mappings add column deduct_account varchar(20);
alter table payroll_mappings add column deduct_partner_id int references partners(id);
