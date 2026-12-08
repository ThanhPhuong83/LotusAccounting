-- Khoản thu / chi định kỳ nhập tay (lương, thuê nhà, điện nước, khoản thu cho thuê…) để đưa vào Dự báo dòng tiền.
create table cash_recurring (
    id           serial primary key,
    company_id   int           not null references companies(id) on delete cascade,
    name         varchar(150)  not null,
    direction    varchar(3)    not null check (direction in ('in', 'out')),
    amount       numeric(18,2) not null check (amount > 0),
    frequency    varchar(10)   not null default 'monthly' check (frequency in ('monthly', 'quarterly', 'yearly')),
    day_of_month int           not null default 1 check (day_of_month between 1 and 31),
    start_date   date          not null,
    end_date     date,
    account      varchar(20),
    note         varchar(500),
    is_active    boolean       not null default true,
    check (end_date is null or end_date >= start_date)
);
create index ix_cash_recurring_company on cash_recurring (company_id);
