-- 225: CRM — khách tiềm năng (lead) tách khỏi cơ hội bán hàng. Tiếp nhận từ nhiều nguồn, phân bổ người phụ trách, phát hiện trùng (điện thoại / email / MST
--   với lead khác, khách hàng, người liên hệ), chăm sóc (hoạt động gắn lead), rồi chuyển thành khách hàng (+ người liên hệ, + cơ hội) hoặc loại (kèm lý do).
--   Trạng thái: new (mới) → contacted (đã liên hệ) → qualified (đủ điều kiện) → converted (đã chuyển); disqualified (loại) mở lại được.
create table if not exists crm_leads (
    id                        serial        primary key,
    company_id                int           not null references companies(id) on delete cascade,
    code                      varchar(30)   not null,
    full_name                 varchar(150),
    title                     varchar(100),
    company_name              varchar(250),
    tax_code                  varchar(20),
    phone                     varchar(50),
    email                     varchar(150),
    address                   varchar(500),
    source                    varchar(50),
    interest                  text,
    expected_value            numeric(18,2) check (expected_value is null or expected_value >= 0),
    status                    varchar(15)   not null default 'new' check (status in ('new', 'contacted', 'qualified', 'disqualified', 'converted')),
    owner_id                  int references users(id) on delete set null,
    disqualify_reason         text,
    note                      text,
    converted_partner_id      int references partners(id) on delete set null,
    converted_contact_id      int references crm_contacts(id) on delete set null,
    converted_opportunity_id  int references crm_opportunities(id) on delete set null,
    converted_at              timestamptz,
    created_by                int references users(id) on delete set null,
    created_at                timestamptz   not null default now(),
    updated_at                timestamptz,
    unique (company_id, code),
    check (full_name is not null or company_name is not null)
);
create index if not exists ix_crm_leads_company on crm_leads(company_id, status, owner_id);

alter table crm_activities add column if not exists lead_id int references crm_leads(id) on delete cascade;
create index if not exists ix_crm_act_lead on crm_activities(lead_id);
alter table crm_opportunities add column if not exists lead_id int references crm_leads(id) on delete set null;

create trigger trg_change_log after insert or update or delete on crm_leads
    for each row execute function erp_change_log('id', '', '');
