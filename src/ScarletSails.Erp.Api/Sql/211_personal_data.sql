-- 211: Bảo vệ dữ liệu cá nhân (theo đơn vị).
--   pdp_settings: đơn vị xử lý dữ liệu, người phụ trách bảo vệ dữ liệu cá nhân + liên hệ, số ngày trả lời yêu cầu (đơn vị tự đặt theo quy định hiện hành — phần mềm không đặt sẵn).
--   pdp_requests: sổ yêu cầu của chủ thể dữ liệu (xem / sửa / xoá / hạn chế xử lý / phản đối / rút đồng ý) — hạn trả lời, trạng thái, kết quả, người xử lý.
--   Ẩn danh trường liên hệ của đối tượng (điện thoại, email, địa chỉ, CCCD, tài khoản ngân hàng…) — chứng từ đã lập giữ nguyên; thay đổi ghi ở nhật ký thay đổi.
create table pdp_settings (
    company_id      int primary key references companies(id) on delete cascade,
    controller_name varchar(200),
    dpo_name        varchar(150),
    dpo_email       varchar(200),
    dpo_phone       varchar(40),
    response_days   int check (response_days between 1 and 365),
    notes           text,
    updated_at      timestamptz not null default now()
);

create table pdp_requests (
    id            serial primary key,
    company_id    int           not null references companies(id) on delete cascade,
    subject_type  varchar(10)   not null check (subject_type in ('partner', 'other')),
    partner_id    int references partners(id) on delete set null,
    subject_name  varchar(200)  not null,
    contact       varchar(200),
    kind          varchar(20)   not null check (kind in ('access', 'correct', 'delete', 'restrict', 'object', 'withdraw_consent', 'other')),
    detail        text,
    received_on   date          not null,
    due_on        date,
    status        varchar(12)   not null default 'new' check (status in ('new', 'in_progress', 'done', 'rejected')),
    result        text,
    handled_by    int references users(id) on delete set null,
    created_by    int references users(id) on delete set null,
    created_at    timestamptz   not null default now(),
    closed_at     timestamptz   -- partner_id null khi đối tượng bị xoá: yêu cầu giữ tên chủ thể.
);
create index ix_pdp_requests_company on pdp_requests (company_id, status, due_on);

create trigger trg_change_log after insert or update or delete on pdp_settings
    for each row execute function erp_change_log('company_id', '', '');
create trigger trg_change_log after insert or update or delete on pdp_requests
    for each row execute function erp_change_log('id', '', '');
