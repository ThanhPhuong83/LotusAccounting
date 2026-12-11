-- 117: hàng về trước, hoá đơn về sau. Hoá đơn mua đánh dấu "chưa nhận hoá đơn" (invoice_later) ghi Nợ kho / Có 331 tiền hàng, không thuế GTGT;
-- khi hoá đơn về lập "Nhận hoá đơn" (invoice_receipts): chứng từ NH Nợ 1331 / Có 331 tiền thuế theo hoá đơn, lên bảng kê mua vào kỳ nhận;
-- số / ngày hoá đơn chép về các hoá đơn mua đã nhận. Hoá đơn mua đã nhận hoá đơn không sửa / xoá / bỏ ghi sổ được (xoá lần nhận trước).
alter table vouchers add column if not exists invoice_later boolean not null default false;

create table if not exists invoice_receipts (
    id bigserial primary key,
    company_id int not null references companies(id) on delete cascade,
    partner_id int not null references partners(id) on delete cascade,
    receipt_date date not null,
    invoice_series varchar(20),
    invoice_no varchar(30) not null,
    invoice_date date not null,
    description varchar(500),
    net_amount numeric(18, 2) not null default 0,
    vat_amount numeric(18, 2) not null default 0,
    voucher_id bigint references vouchers(id) on delete set null,
    created_by int references users(id) on delete set null,
    created_at timestamptz not null default now()
);
create index if not exists ix_invoice_receipts_company on invoice_receipts(company_id, receipt_date);

alter table vouchers add column if not exists invoice_receipt_id bigint references invoice_receipts(id) on delete set null;
create index if not exists ix_vouchers_invoice_receipt on vouchers(invoice_receipt_id) where invoice_receipt_id is not null;
create index if not exists ix_vouchers_invoice_later on vouchers(company_id, partner_id) where invoice_later;
