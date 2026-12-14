-- 197: Xuất nền báo cáo phân tích — yêu cầu xuất Excel bảng lớn đưa vào hàng chờ, tác vụ nền (ReportExportWorker) chạy lại báo cáo và ghi tệp;
-- người yêu cầu tải về khi xong. Tệp giữ trong CSDL đến hết hạn (ReportExport:KeepHours) rồi tác vụ dọn xoá cả dòng.

create table report_exports (
    id           bigserial primary key,
    company_id   integer not null references companies(id) on delete cascade,
    user_id      integer not null references users(id) on delete cascade,
    report_code  varchar(80) not null,
    file_name    varchar(200) not null,
    request      jsonb not null,                    -- thân yêu cầu xuất như POST /report-engine/<mã>/xlsx (query, columns, title, ...)
    status       varchar(10) not null default 'queued' check (status in ('queued', 'running', 'done', 'error', 'cancelled')),
    rows_count   integer,
    size_bytes   bigint,
    error        text,
    content      bytea,
    created_at   timestamptz not null default now(),
    started_at   timestamptz,
    finished_at  timestamptz
);
create index ix_report_exports_user on report_exports (user_id, company_id, created_at desc);
create index ix_report_exports_queue on report_exports (id) where status = 'queued';
