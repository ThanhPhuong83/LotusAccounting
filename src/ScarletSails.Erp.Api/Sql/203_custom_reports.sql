-- 203: Báo cáo tự thiết kế — dựng trên nguồn số liệu có sẵn của động cơ báo cáo (source_code = mã báo cáo phân tích), không SQL tự do.
-- definition = thiết kế (nhóm, chi tiết, tổng, nháp, sắp xếp / N đầu, so sánh kỳ, lọc cố định, cột hiện + thứ tự, cột tự tính bằng công thức trên chỉ tiêu).
-- role_ids null = mọi người xem được báo cáo nguồn; có = chỉ vai trò được chọn (và người lập, quản trị). Quyền xem / xuất số liệu luôn theo báo cáo nguồn.
create table custom_reports (
    id           serial primary key,
    company_id   int          not null references companies(id) on delete cascade,
    source_code  varchar(80)  not null,
    name         varchar(150) not null,
    description  varchar(500),
    definition   jsonb        not null,
    role_ids     int[],
    active       boolean      not null default true,
    created_by   int          references users(id) on delete set null,
    created_at   timestamptz  not null default now(),
    updated_at   timestamptz  not null default now(),
    unique (company_id, name)
);
create index ix_custom_reports_company on custom_reports (company_id, source_code);

create trigger trg_change_log after insert or update or delete on custom_reports
    for each row execute function erp_change_log('id', '', '');
