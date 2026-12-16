-- 247: nhập kho từ ảnh chụp / bản quét phiếu nhập kho, phiếu giao hàng. Ảnh + số liệu đọc được chờ người dùng soát; tạo chứng từ nháp xong thì ảnh thành
-- tệp đính kèm của chứng từ và dòng này bị xoá.
create table receipt_scans (
    id           bigserial primary key,
    company_id   int          not null references companies(id) on delete cascade,
    file_name    varchar(255) not null,
    content_type varchar(100) not null,
    size_bytes   int          not null,
    sha256       char(64)     not null,
    content      bytea        not null,
    read_by      varchar(5)   check (read_by in ('pdf', 'ocr', 'ai')),   -- null = chưa đọc được, nhập tay
    data         jsonb        not null default '{}'::jsonb,
    created_by   int          references users(id) on delete set null,
    created_at   timestamptz  not null default now(),
    updated_at   timestamptz  not null default now()
);
create index ix_receipt_scans_company on receipt_scans (company_id, id);
create unique index ux_receipt_scans_file on receipt_scans (company_id, sha256);
alter table receipt_scans alter column content set storage external;

-- Đọc phiếu bằng AI: off không dùng; local chỉ AI chạy trên chính máy chủ (ảnh không ra ngoài); any cho gửi ảnh tới nhà cung cấp AI đã khai của đơn vị.
alter table company_settings add column if not exists scan_ai varchar(5) not null default 'off' check (scan_ai in ('off', 'local', 'any'));

alter table ai_usage drop constraint ai_usage_feature_check;
alter table ai_usage add constraint ai_usage_feature_check check (feature in ('chat', 'insights', 'test', 'errors', 'help', 'scan'));
