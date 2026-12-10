-- =====================================================================
-- 089_payment_orders: lệnh chi gửi ngân hàng dạng ISO 20022 pain.001.001.03 (xuất từ giấy báo nợ / phiếu chi tiền gửi) và số tham chiếu của khách
-- hàng (EndToEndId) trên dòng sao kê — nhập sao kê camt / MT940 thì tự khớp dòng với chứng từ theo EndToEndId trước khi khớp theo số tiền + ngày.
-- =====================================================================

alter table bank_statement_lines add column client_reference varchar(100);

create table payment_orders (
    id              serial primary key,
    company_id      int          not null references companies(id) on delete cascade,
    bank_account_id int          not null references bank_accounts(id),
    msg_id          varchar(35)  not null,
    execution_date  date         not null,
    tx_count        int          not null,
    total           numeric(18,2) not null,
    xml             text         not null,
    created_by      int,
    created_at      timestamptz  not null default now(),
    unique (company_id, msg_id)
);

create table payment_order_items (
    order_id      int           not null references payment_orders(id) on delete cascade,
    voucher_id    bigint        not null references vouchers(id) on delete cascade,
    end_to_end_id varchar(35)   not null,
    amount        numeric(18,2) not null,
    primary key (order_id, voucher_id)
);
create index ix_payment_order_items_voucher on payment_order_items (voucher_id);
