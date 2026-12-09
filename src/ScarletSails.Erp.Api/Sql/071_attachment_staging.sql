-- 071: Tệp giữ tạm khi nhập gói hoá đơn mua (ZIP / nhiều XML + PDF): máy chủ giải nén, đọc XML, giữ XML + PDF ở đây;
-- khi lập hoá đơn mua thì chuyển thành tệp đính kèm của chứng từ trong cùng giao dịch rồi xoá. Chỉ người tải lên dùng được token của mình.
-- Không lập chứng từ thì tự xoá sau 1 ngày (dọn mỗi lần tải gói mới).
create table attachment_staging (
    token        uuid primary key,
    company_id   int          not null references companies(id) on delete cascade,
    user_id      int          not null references users(id) on delete cascade,
    file_name    varchar(255) not null,
    content_type varchar(100) not null,
    size_bytes   int          not null,
    sha256       char(64)     not null,
    content      bytea        not null,
    created_at   timestamptz  not null default now()
);
create index ix_attachment_staging_created on attachment_staging (created_at);
create index ix_attachment_staging_company on attachment_staging (company_id);
alter table attachment_staging alter column content set storage external;
