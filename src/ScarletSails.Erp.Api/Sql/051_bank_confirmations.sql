-- Xác nhận số dư tiền gửi ngân hàng (VNĐ, ngoại tệ, vàng gửi ngân hàng TK 1123): số dư sổ tại ngày so với số ngân hàng xác nhận
-- (thư xác nhận / sao kê); chênh lệch chưa rõ nguyên nhân ghi theo số ngân hàng qua 1388 / 3388.
create table bank_confirmations (
    id               serial primary key,
    company_id       int           not null references companies(id) on delete cascade,
    confirm_no       varchar(30)   not null,
    confirm_date     date          not null,
    bank_account_id  int           not null references bank_accounts(id),
    account          varchar(20)   not null,
    currency         char(3)       not null references currencies(code),
    book_fc          numeric(18,2) not null default 0,   -- nguyên tệ / khối lượng trên sổ (VND: 0)
    book_balance     numeric(18,2) not null default 0,   -- VNĐ trên sổ
    confirmed_fc     numeric(18,2) not null default 0,   -- nguyên tệ / khối lượng ngân hàng xác nhận (VND: 0)
    confirmed_amount numeric(18,2) not null default 0,   -- VND: số ngân hàng xác nhận; ngoại tệ / vàng: VNĐ sổ − VNĐ chênh lệch
    rate             numeric(18,4),                      -- tỷ giá / giá vàng quy đổi chênh lệch
    reference        varchar(100),                       -- số thư xác nhận / sao kê
    reason           text,
    conclusion       text,
    voucher_id       bigint references vouchers(id) on delete set null,
    created_by       int,
    created_at       timestamptz   not null default now(),
    unique (company_id, confirm_no)
);
create index bank_confirmations_company_idx on bank_confirmations(company_id, confirm_date);
