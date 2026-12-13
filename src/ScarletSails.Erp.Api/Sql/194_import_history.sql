-- 194: Lịch sử nhập dữ liệu (C4). Mỗi lần gửi tệp nhập (Excel danh mục / số dư / chứng từ / hoá đơn / chi phí mua, sao kê ngân hàng, hoá đơn XML)
-- — kể cả kiểm tra thử và lần bị từ chối — ghi một dòng import_runs; tệp gốc lưu theo nơi lưu tệp đính kèm đang cấu hình (CSDL / thư mục / S3) kèm
-- SHA-256, tự xoá sau file_retention_days (dòng lịch sử giữ lại). Chứng từ / sao kê / hoá đơn đầu vào tạo ra ghi vào import_run_docs để hoàn tác.

create table import_runs (
    id              bigserial primary key,
    company_id      integer not null references companies(id) on delete cascade,
    user_id         integer references users(id) on delete set null,
    source          varchar(60) not null,                  -- import:partners, voucher-import, trade-import, cost-import, bank-statement, input-invoices, purchase-xml, sales-xml
    mode            varchar(10) not null check (mode in ('preview', 'apply')),
    status          varchar(10) not null check (status in ('ok', 'partial', 'error', 'failed')),
    -- ok: hợp lệ hết (đã ghi / kiểm tra không lỗi); partial: một phần ghi được (tệp lỗi bỏ qua); error: có dòng lỗi, không ghi gì; failed: bị từ chối / lỗi hệ thống
    http_status     integer not null,
    message         text,
    error_ref       varchar(40),                           -- mã lỗi ở Nhật ký lỗi hệ thống khi lỗi hệ thống
    total_rows      integer not null default 0,
    created_count   integer not null default 0,
    updated_count   integer not null default 0,
    error_count     integer not null default 0,
    warning_count   integer not null default 0,
    errors          jsonb not null default '[]',           -- [{row, key, message, level}] tối đa 500
    options         jsonb not null default '{}',           -- tham số lần nhập (ghi sổ, thay toàn bộ, tài khoản ngân hàng…)
    started_at      timestamptz not null default now(),
    duration_ms     integer not null default 0,
    file_name       text,
    file_count      integer not null default 0,
    file_size       bigint not null default 0,
    file_sha256     varchar(64),
    file_storage    varchar(10) check (file_storage in ('db', 'disk', 's3')),  -- trống = không lưu tệp
    file_note       text,                                  -- lý do không lưu (kiểm tra thử không lỗi, quá dung lượng…)
    file_deleted_at timestamptz,
    ip              varchar(64),
    undone_at       timestamptz,
    undone_by       integer references users(id) on delete set null,
    undo_summary    text
);
create index ix_import_runs_company on import_runs (company_id, started_at desc);
create index ix_import_runs_user on import_runs (user_id, company_id, started_at desc);
create index ix_import_runs_file on import_runs (started_at) where file_storage is not null and file_deleted_at is null;

-- Nội dung tệp khi nơi lưu là CSDL (tách bảng để danh sách không đọc bytea).
create table import_run_data (
    run_id   bigint primary key references import_runs(id) on delete cascade,
    content  bytea not null
);

-- Chứng từ / sao kê / hoá đơn đầu vào do lần nhập tạo ra. fingerprint: dấu trạng thái lúc ghi — khác khi hoàn tác = đã sửa / dùng tiếp, bỏ qua.
create table import_run_docs (
    id           bigserial primary key,
    run_id       bigint not null references import_runs(id) on delete cascade,
    doc_kind     varchar(20) not null check (doc_kind in ('voucher', 'trade', 'statement', 'input_invoice')),
    doc_id       bigint not null,
    doc_no       text,
    fingerprint  text,
    undo_status  varchar(10) check (undo_status in ('deleted', 'skipped', 'gone')),
    undo_note    text,
    unique (run_id, doc_kind, doc_id)
);
create index ix_import_run_docs_doc on import_run_docs (doc_kind, doc_id);

create table import_settings (
    id                   integer primary key check (id = 1),
    file_retention_days  integer not null default 90 check (file_retention_days between 1 and 3650),
    run_retention_days   integer check (run_retention_days between 30 and 36500),  -- trống = giữ lịch sử mãi
    max_store_mb         integer not null default 50 check (max_store_mb between 1 and 1024),  -- tệp (gói) lớn hơn không lưu
    store_preview        varchar(10) not null default 'errors' check (store_preview in ('never', 'errors', 'always')),
    updated_at           timestamptz,
    updated_by           integer
);
insert into import_settings (id) values (1);

create trigger trg_change_log after insert or update or delete on import_settings
    for each row execute function erp_change_log('id', '', '');
