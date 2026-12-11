-- 108: thuế nhà thầu nước ngoài (phương pháp trực tiếp — bên Việt Nam khấu trừ, nộp thay): mỗi lần thanh toán / ghi nhận một khoản cho nhà thầu
-- lập một chứng từ NT (Nợ chi phí, Nợ 133 phần GTGT được khấu trừ / Có 331; Nợ 331 / Có 33311 thuế GTGT, Có 3334 thuế TNDN). Số tiền VND.
create table if not exists contractor_taxes (
    id              serial primary key,
    company_id      int           not null references companies(id) on delete cascade,
    voucher_id      bigint        references vouchers(id) on delete set null,
    doc_date        date          not null,
    partner_id      int           not null references partners(id),
    contract_no     varchar(100),
    description     varchar(500),
    business_type   varchar(30)   not null,
    method          varchar(5)    not null check (method in ('gross', 'net')),
    amount          numeric(18,2) not null check (amount > 0),
    vat_rate        numeric(6,3)  not null check (vat_rate >= 0 and vat_rate < 100),
    cit_rate        numeric(6,3)  not null check (cit_rate >= 0 and cit_rate < 100),
    vat_revenue     numeric(18,2) not null,
    vat             numeric(18,2) not null,
    cit_revenue     numeric(18,2) not null,
    cit             numeric(18,2) not null,
    net_payable     numeric(18,2) not null,
    expense_account varchar(20)   not null,
    payable_account varchar(20)   not null,
    vat_account     varchar(20)   not null,
    cit_account     varchar(20)   not null,
    input_vat_account varchar(20),
    created_by      int,
    created_at      timestamptz   not null default now()
);
create index if not exists ix_contractor_taxes_company_date on contractor_taxes(company_id, doc_date);
