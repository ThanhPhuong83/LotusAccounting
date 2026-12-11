-- 132: thông báo hoá đơn điện tử có sai sót (mẫu 04/SS-HĐĐT) — người bán tự phát hiện (loại 1) hoặc theo thông báo rà soát của cơ quan thuế (loại 2);
-- mỗi dòng là một hoá đơn đã cấp số, tính chất (huỷ / điều chỉnh / thay thế / giải trình), lý do. Nháp → đã gửi → cơ quan thuế tiếp nhận / không tiếp nhận.
create table if not exists einvoice_error_notices (
    id              serial primary key,
    company_id      int           not null references companies(id) on delete cascade,
    kind            smallint      not null check (kind in (1, 2)),
    notice_date     date          not null,
    place           varchar(100),
    tax_notice_no   varchar(60),
    tax_notice_date date,
    status          varchar(10)   not null default 'draft' check (status in ('draft', 'sent', 'accepted', 'rejected')),
    sent_date       date,
    transaction_no  varchar(60),
    result_date     date,
    result_no       varchar(60),
    reject_reason   varchar(1000),
    note            varchar(1000),
    created_by      int,
    created_at      timestamptz   not null default now(),
    updated_at      timestamptz
);
create index if not exists ix_einvoice_error_notices_company on einvoice_error_notices (company_id, notice_date desc);

create table if not exists einvoice_error_notice_lines (
    id          serial primary key,
    notice_id   int           not null references einvoice_error_notices(id) on delete cascade,
    line_no     int           not null,
    einvoice_id bigint        not null references einvoices(id),
    nature      varchar(10)   not null check (nature in ('cancel', 'adjust', 'replace', 'explain')),
    reason      varchar(500)  not null,
    unique (notice_id, einvoice_id)
);
create index if not exists ix_einvoice_error_notice_lines_einvoice on einvoice_error_notice_lines (einvoice_id);
