-- 177: bảng tổng hợp dữ liệu hoá đơn điện tử gửi cơ quan thuế (Mẫu 01/TH-HĐĐT Phụ lục III TT 91/2026/TT-BTC; XML BTHDLieu QĐ 1233/QĐ-CT Phần II mục IV.1).
-- Áp dụng cho hoá đơn không mã thuộc điểm a.1 khoản 3 Điều 16 NĐ 254/2026/NĐ-CP: ký hiệu đánh dấu "chuyển dữ liệu theo bảng tổng hợp".
-- Dòng bảng là bản chụp dữ liệu hoá đơn lúc lập (bảng đã gửi không đổi theo dữ liệu sau này).
alter table einvoice_series add column if not exists summary_transfer boolean not null default false;

create table if not exists einvoice_summaries (
    id              serial primary key,
    company_id      int           not null references companies(id) on delete cascade,
    period_type     char(1)       not null check (period_type in ('T', 'Q')),
    period_year     int           not null check (period_year between 2000 and 2999),
    period_no       int           not null check (period_no between 1 and 12),
    first_time      boolean       not null,
    supplement_no   int           check (supplement_no between 1 and 999),
    seq_no          int           not null check (seq_no between 1 and 99999),
    currency        varchar(3)    not null default 'VND',
    goods_type      smallint      not null default 9 check (goods_type in (2, 9)),
    summary_date    date          not null,
    place           varchar(50),
    error_list_id   int           references einvoice_error_lists(id),
    status          varchar(10)   not null default 'draft' check (status in ('draft', 'sent', 'accepted', 'rejected')),
    sent_date       date,
    transaction_no  varchar(60),
    result_date     date,
    result_no       varchar(60),
    reject_reason   varchar(1000),
    note            varchar(1000),
    created_by      int,
    created_at      timestamptz   not null default now(),
    updated_at      timestamptz,
    check ((first_time and supplement_no is null) or (not first_time and supplement_no is not null)),
    check (period_type = 'T' or period_no between 1 and 4),
    unique (company_id, period_type, period_year, period_no, seq_no)
);
create index if not exists ix_einvoice_summaries_company on einvoice_summaries (company_id, period_year desc, period_no desc);

create table if not exists einvoice_summary_rows (
    id              serial primary key,
    summary_id      int            not null references einvoice_summaries(id) on delete cascade,
    line_no         int            not null,
    einvoice_id     bigint         references einvoices(id),
    status          smallint       not null check (status in (0, 2, 3, 4, 5)),
    template_code   varchar(11)    not null,
    serial          varchar(8)     not null,
    invoice_no      int            not null,
    issue_date      date           not null,
    buyer_name      varchar(400),
    buyer_tax_code  varchar(14),
    buyer_address   varchar(400),
    customer_code   varchar(50),
    item_code       varchar(50),
    item_name       varchar(500)   not null,
    unit            varchar(50),
    quantity        numeric(21, 6),
    net_amount      numeric(21, 6) not null,
    vat_rate        varchar(11),
    vat_amount      numeric(21, 6) not null,
    total_amount    numeric(21, 6) not null,
    exchange_rate   numeric(9, 2),
    rel_legal_type  smallint,
    rel_template    varchar(11),
    rel_serial      varchar(8),
    rel_invoice_no  int,
    reason_code     smallint,
    note            varchar(255),
    unique (summary_id, line_no)
);
create index if not exists ix_einvoice_summary_rows_einvoice on einvoice_summary_rows (einvoice_id);
