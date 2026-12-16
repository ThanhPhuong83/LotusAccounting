-- 254: lời hẹn trả nợ của khách (agent Thu hồi công nợ). Mỗi khách một lời hẹn đang chờ; đến hạn agent so với tiền đã thu để biết khách giữ lời hay không.
create table debt_promises (
    id            bigserial primary key,
    company_id    int           not null references companies(id) on delete cascade,
    partner_id    int           not null references partners(id) on delete cascade,
    promised_date date          not null,
    amount        numeric(20, 2) not null check (amount > 0),
    note          varchar(500),
    status        varchar(10)   not null default 'open' check (status in ('open', 'kept', 'broken', 'cancelled')),
    received      numeric(20, 2),
    created_by    int           references users(id) on delete set null,
    created_at    timestamptz   not null default now(),
    closed_at     timestamptz
);
create unique index ux_debt_promises_open on debt_promises (company_id, partner_id) where status = 'open';
create index ix_debt_promises_partner on debt_promises (company_id, partner_id, id desc);
