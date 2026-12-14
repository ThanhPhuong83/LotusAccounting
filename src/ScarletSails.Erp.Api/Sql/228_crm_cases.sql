-- 228: CRM — phiếu yêu cầu / khiếu nại của khách (case / ticket) có hạn xử lý (SLA).
--   crm_sla_policies: theo đơn vị và mức ưu tiên — số giờ phải phản hồi lần đầu, số giờ phải giải quyết (giờ lịch, tính từ lúc tiếp nhận). Giá trị khởi tạo
--     chỉ là mặc định của phần mềm để bắt đầu dùng — quản trị chỉnh theo cam kết dịch vụ thực tế của doanh nghiệp.
--   crm_cases: mã, khách (đối tượng) + người liên hệ, tiêu đề, nội dung, phân loại, mức ưu tiên, kênh tiếp nhận, người xử lý, trạng thái
--     (new mới → in_progress đang xử lý ⇄ waiting_customer chờ khách → resolved đã giải quyết → closed đóng; cancelled huỷ), hạn phản hồi / giải quyết
--     (chốt lúc tiếp nhận theo chính sách), lúc phản hồi đầu, lúc giải quyết / đóng, cách giải quyết, mức hài lòng 1–5.
--   crm_case_events: dòng thời gian của phiếu (trao đổi gửi khách / ghi chú nội bộ, đổi trạng thái, đổi người xử lý).
create table if not exists crm_sla_policies (
    company_id            int          not null references companies(id) on delete cascade,
    priority              varchar(10)  not null check (priority in ('low', 'normal', 'high', 'urgent')),
    first_response_hours  int          not null check (first_response_hours between 1 and 8760),
    resolve_hours         int          not null check (resolve_hours between 1 and 8760),
    updated_at            timestamptz,
    updated_by            int references users(id) on delete set null,
    primary key (company_id, priority),
    check (resolve_hours >= first_response_hours)
);

create table if not exists crm_cases (
    id                   serial        primary key,
    company_id           int           not null references companies(id) on delete cascade,
    code                 varchar(30)   not null,
    partner_id           int references partners(id) on delete set null,
    contact_id           int references crm_contacts(id) on delete set null,
    requester_name       varchar(150),
    requester_phone      varchar(50),
    requester_email      varchar(150),
    subject              varchar(250)  not null,
    description          text,
    category             varchar(50),
    priority             varchar(10)   not null default 'normal' check (priority in ('low', 'normal', 'high', 'urgent')),
    channel              varchar(10)   not null default 'phone' check (channel in ('phone', 'email', 'web', 'zalo', 'direct', 'other')),
    status               varchar(20)   not null default 'new' check (status in ('new', 'in_progress', 'waiting_customer', 'resolved', 'closed', 'cancelled')),
    owner_id             int references users(id) on delete set null,
    received_at          timestamptz   not null default now(),
    first_response_due   timestamptz   not null,
    resolve_due          timestamptz   not null,
    first_responded_at   timestamptz,
    resolved_at          timestamptz,
    closed_at            timestamptz,
    resolution           text,
    satisfaction         smallint      check (satisfaction between 1 and 5),
    satisfaction_note    text,
    order_id             int references orders(id) on delete set null,
    voucher_id           bigint references vouchers(id) on delete set null,
    created_by           int references users(id) on delete set null,
    created_at           timestamptz   not null default now(),
    updated_at           timestamptz,
    unique (company_id, code),
    check (partner_id is not null or requester_name is not null)
);
create index if not exists ix_crm_cases_company on crm_cases(company_id, status, owner_id);
create index if not exists ix_crm_cases_partner on crm_cases(partner_id);

create table if not exists crm_case_events (
    id          bigserial     primary key,
    case_id     int           not null references crm_cases(id) on delete cascade,
    kind        varchar(10)   not null check (kind in ('reply', 'note', 'status', 'assign')),
    body        text,
    from_value  varchar(30),
    to_value    varchar(30),
    user_id     int references users(id) on delete set null,
    at          timestamptz   not null default now()
);
create index if not exists ix_crm_case_events_case on crm_case_events(case_id, at);

create trigger trg_change_log after insert or update or delete on crm_sla_policies
    for each row execute function erp_change_log('company_id,priority', '', '');
create trigger trg_change_log after insert or update or delete on crm_cases
    for each row execute function erp_change_log('id', '', '');
