-- 119: hộp hoá đơn đầu vào — hoá đơn điện tử người bán gửi (tệp XML), lưu trước khi hạch toán để đối chiếu với chứng từ mua (chưa hạch toán, trùng, lệch tiền /
-- thuế). Hoá đơn nhập qua "Nhập hoá đơn mua từ tệp XML" cũng vào hộp. Một hoá đơn một dòng (MST người bán + ký hiệu + số).
create table if not exists input_invoices (
    id bigserial primary key,
    company_id int not null references companies(id) on delete cascade,
    seller_tax_code varchar(20) not null,
    seller_name varchar(400) not null,
    seller_address varchar(500),
    template_code varchar(20),
    invoice_series varchar(20) not null default '',
    invoice_no varchar(30) not null,
    invoice_date date,
    currency varchar(3) not null default 'VND',
    exchange_rate numeric(18, 4) not null default 1,
    net_amount numeric(18, 2) not null default 0,
    vat_amount numeric(18, 2) not null default 0,
    total_amount numeric(18, 2) not null default 0,
    groups jsonb not null default '[]',
    xml text,
    file_name varchar(255),
    source varchar(12) not null default 'upload' check (source in ('upload', 'xml-import')),
    ignored boolean not null default false,
    note varchar(500),
    created_by int references users(id) on delete set null,
    created_at timestamptz not null default now(),
    unique (company_id, seller_tax_code, invoice_series, invoice_no)
);
create index if not exists ix_input_invoices_date on input_invoices(company_id, invoice_date);
