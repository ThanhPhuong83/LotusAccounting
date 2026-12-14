-- 224: CRM — danh bạ người liên hệ của khách hàng / nhà cung cấp (một đối tượng nhiều người: chức vụ, phòng ban, điện thoại, email, sinh nhật,
--   vai trò trong quyết định mua, người liên hệ chính). Cơ hội bán hàng và hoạt động chăm sóc gắn được với người liên hệ.
--   Dữ liệu cũ: ô "Người liên hệ" (partners.contact_person) của mỗi đối tượng được chuyển thành người liên hệ chính (giữ nguyên ô cũ).
create table if not exists crm_contacts (
    id             serial        primary key,
    company_id     int           not null references companies(id) on delete cascade,
    partner_id     int           not null references partners(id) on delete cascade,
    full_name      varchar(150)  not null,
    title          varchar(100),
    department     varchar(100),
    phone          varchar(50),
    mobile         varchar(50),
    email          varchar(150),
    birthday       date,
    decision_role  varchar(20)   check (decision_role in ('decision_maker', 'influencer', 'user', 'gatekeeper', 'other')),
    is_primary     boolean       not null default false,
    is_active      boolean       not null default true,
    note           text,
    created_by     int references users(id) on delete set null,
    created_at     timestamptz   not null default now(),
    updated_at     timestamptz
);
create unique index if not exists ux_crm_contacts_primary on crm_contacts(partner_id) where is_primary;
create index if not exists ix_crm_contacts_partner on crm_contacts(company_id, partner_id);

insert into crm_contacts(company_id, partner_id, full_name, is_primary)
select company_id, id, left(trim(contact_person), 150), true from partners where nullif(trim(contact_person), '') is not null;

alter table crm_opportunities add column if not exists contact_id int references crm_contacts(id) on delete set null;
alter table crm_activities add column if not exists contact_id int references crm_contacts(id) on delete set null;

create trigger trg_change_log after insert or update or delete on crm_contacts
    for each row execute function erp_change_log('id', '', '');
