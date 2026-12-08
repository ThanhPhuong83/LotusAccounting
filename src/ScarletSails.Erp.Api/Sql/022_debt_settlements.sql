-- =====================================================================
-- 022_debt_settlements: đối trừ đích danh chứng từ thanh toán (thu / chi / bù trừ…) với hoá đơn công nợ,
-- và nhắc nợ quá hạn qua email.
-- Không ghi sổ: chỉ chỉ ra tiền của chứng từ nào trả cho hoá đơn nào. Phần chưa đối trừ vẫn trừ theo hạn sớm nhất trước.
-- =====================================================================

create table debt_settlements (
    id                 bigserial primary key,
    company_id         int           not null references companies(id) on delete cascade,
    account            varchar(20)   not null,
    partner_id         int           not null references partners(id) on delete cascade,
    payment_voucher_id bigint        not null references vouchers(id) on delete cascade,   -- chứng từ ghi giảm công nợ
    invoice_voucher_id bigint references vouchers(id) on delete cascade,                   -- chứng từ ghi tăng (hoá đơn)
    opening_invoice_id int references opening_invoices(id) on delete cascade,              -- hoặc hoá đơn đầu kỳ
    amount             numeric(18,2) not null check (amount > 0),
    created_by         int,
    created_at         timestamptz   not null default now(),
    check ((invoice_voucher_id is null) <> (opening_invoice_id is null))
);
create index ix_debt_settlements_partner on debt_settlements (company_id, account, partner_id);
create index ix_debt_settlements_payment on debt_settlements (payment_voucher_id);
create index ix_debt_settlements_invoice on debt_settlements (invoice_voucher_id);
create index ix_debt_settlements_opening on debt_settlements (opening_invoice_id);

-- Nhắc nợ quá hạn cho khách hàng (TK 131) qua email: bật / tắt và số ngày giữa hai lần nhắc cùng một khách.
alter table mail_settings add column remind_debt boolean not null default false;
alter table mail_settings add column remind_debt_days int not null default 7 check (remind_debt_days between 1 and 90);

create table debt_reminders (
    id             bigserial primary key,
    company_id     int           not null references companies(id) on delete cascade,
    partner_id     int           not null references partners(id) on delete cascade,
    account        varchar(20)   not null,
    to_address     varchar(150)  not null,
    overdue_amount numeric(18,2) not null default 0,
    invoices       int           not null default 0,
    status         varchar(10)   not null check (status in ('sent', 'failed')),
    error          text,
    sent_by        int,                                -- null = tự động
    sent_at        timestamptz   not null default now()
);
create index ix_debt_reminders_partner on debt_reminders (company_id, partner_id, sent_at desc);
