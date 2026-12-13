-- 179: sổ thông báo của cơ quan thuế về hoá đơn điện tử (các mẫu Phụ lục IV Thông tư 91/2026/TT-BTC): 01/TB-TNĐT, 01/TB-ĐKĐT, 01/TB-SSĐT, 01/TB-RSĐT,
-- 01/TB-KTDL, 01/TB-BSTT-NNT, 01/TB-NSD, 01/TB-SD, 01/TB-SDPS, 01/TB-KTT và thông báo khác. Hạn xử lý: 01/TB-RSĐT 02 ngày kể từ ngày nhận (mẫu 01/TB-RSĐT),
-- 01/TB-BSTT-NNT theo ngày ghi trên thông báo. 01/TB-RSĐT trả lời bằng 04/SS-HĐĐT loại 2 (giải trình) — reply_error_notice_id.
-- 01/TB-NSD có hiệu lực: không phát hành hoá đơn (scope all / cash_register) trừ khi có 01/TB-SD sau đó.
create table if not exists einvoice_tax_notices (
    id                    serial primary key,
    company_id            int           not null references companies(id) on delete cascade,
    form                  varchar(6)    not null check (form in ('tndt', 'dkdt', 'ssdt', 'rsdt', 'ktdl', 'bstt', 'nsd', 'sd', 'sdps', 'ktt', 'other')),
    notice_no             varchar(60)   not null,
    notice_date           date          not null,
    received_date         date          not null,
    authority             varchar(200),
    content               varchar(2000),
    result                varchar(10)   check (result is null or result in ('accepted', 'rejected')),
    due_date              date,
    effective_from        timestamp,
    effective_to          timestamp,
    scope                 varchar(15)   check (scope is null or scope in ('all', 'cash_register')),
    status                varchar(10)   not null default 'open' check (status in ('open', 'done')),
    reply_date            date,
    reply_note            varchar(1000),
    reply_error_notice_id int           references einvoice_error_notices(id) on delete set null,
    note                  varchar(1000),
    created_by            int,
    created_at            timestamptz   not null default now(),
    updated_at            timestamptz,
    unique (company_id, form, notice_no, notice_date)
);
create index if not exists ix_einvoice_tax_notices_company on einvoice_tax_notices (company_id, received_date desc);

-- Hoá đơn nêu trên thông báo (01/TB-RSĐT: ký hiệu mẫu + ký hiệu, số, ngày lập, loại áp dụng, lý do cần rà soát); einvoice_id = hoá đơn tìm thấy trong phần mềm.
create table if not exists einvoice_tax_notice_lines (
    id            serial primary key,
    notice_id     int           not null references einvoice_tax_notices(id) on delete cascade,
    line_no       int           not null,
    template_code varchar(1)    not null,
    serial        varchar(8)    not null,
    invoice_no    int           not null,
    invoice_date  date,
    apply_type    varchar(100),
    reason        varchar(1000),
    einvoice_id   bigint        references einvoices(id) on delete set null
);
create index if not exists ix_einvoice_tax_notice_lines_notice on einvoice_tax_notice_lines (notice_id);
