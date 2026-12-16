-- 244: tờ khai 01/GTGT — phân bổ thuế đầu vào, khai điều chỉnh.
-- Mục đích sử dụng của hoá đơn trên bảng kê (không ghi = dùng cho hoạt động chịu thuế / bán ra không chịu thuế như trước):
--   mua vào: nontaxable dùng riêng cho hàng không chịu thuế, shared dùng chung (phân bổ theo doanh thu), ineligible không đủ điều kiện khấu trừ;
--   bán ra:  undeclared không phải kê khai, tính nộp thuế GTGT (chỉ tiêu [32a], khác hàng không chịu thuế [26]).
create table if not exists vat_uses (
    company_id int          not null references companies(id) on delete cascade,
    voucher_id bigint       not null references vouchers(id) on delete cascade,
    side       varchar(3)   not null check (side in ('in', 'out')),
    invoice_no varchar(50)  not null default '',
    use        varchar(12)  not null,
    updated_by int,
    updated_at timestamptz  not null default now(),
    primary key (voucher_id, side, invoice_no),
    check ((side = 'in' and use in ('nontaxable', 'shared', 'ineligible')) or (side = 'out' and use = 'undeclared'))
);
create index if not exists ix_vat_uses_company on vat_uses(company_id);

-- Số khai thêm trên tờ khai của kỳ (điều chỉnh kỳ trước, dự án đầu tư, đề nghị hoàn…). source_filing_id: tờ khai bổ sung đã nộp là nguồn của điều chỉnh [37] / [38] —
-- phần đó không lấy qua [22] nữa.
create table if not exists vat_adjustments (
    id               serial primary key,
    company_id       int           not null references companies(id) on delete cascade,
    period_from      date          not null,
    period_to        date          not null,
    code             varchar(4)    not null check (code in ('25', '32b', '34a', '37', '38', '39a', '40b', '42')),
    amount           numeric(18,0) not null check (amount <> 0),
    reason           varchar(500)  not null,
    document_no      varchar(100),
    source_filing_id int           references tax_filings(id),
    created_by       int,
    created_at       timestamptz   not null default now()
);
create index if not exists ix_vat_adjustments_period on vat_adjustments(company_id, period_to);
create unique index if not exists ux_vat_adjustments_source on vat_adjustments(source_filing_id) where source_filing_id is not null;

-- Phiếu kế toán chuyển thuế không được khấu trừ của kỳ khỏi TK 133.
create table if not exists vat_nondeductible_vouchers (
    voucher_id  bigint primary key references vouchers(id) on delete cascade,
    company_id  int    not null references companies(id) on delete cascade,
    period_from date   not null,
    period_to   date   not null
);
