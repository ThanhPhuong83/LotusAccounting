-- 204: Dashboard BI — mỗi ô (widget) lấy số liệu từ một báo cáo phân tích có sẵn hoặc báo cáo tự thiết kế (203): chỉ số (KPI) có so sánh kỳ,
-- biểu đồ cột (N nhóm lớn nhất), đường theo tháng, bảng. Kỳ tương đối (tháng này, quý trước, 12 tháng gần nhất…). Quyền số liệu xét theo từng báo cáo của ô.
-- role_ids null = mọi người có quyền xem báo cáo; có = chỉ vai trò được chọn (và người lập, quản trị).
create table bi_dashboards (
    id           serial primary key,
    company_id   int          not null references companies(id) on delete cascade,
    name         varchar(150) not null,
    description  varchar(500),
    widgets      jsonb        not null default '[]',
    role_ids     int[],
    active       boolean      not null default true,
    created_by   int          references users(id) on delete set null,
    created_at   timestamptz  not null default now(),
    updated_at   timestamptz  not null default now(),
    unique (company_id, name)
);

create trigger trg_change_log after insert or update or delete on bi_dashboards
    for each row execute function erp_change_log('id', '', '');
