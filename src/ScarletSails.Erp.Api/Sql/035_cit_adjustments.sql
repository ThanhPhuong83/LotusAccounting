-- Thuế TNDN: điều chỉnh từ lợi nhuận kế toán sang thu nhập chịu thuế / tính thuế theo quý, và lỗ các năm trước còn được chuyển.
create table cit_adjustments (
    id           serial primary key,
    company_id   int            not null references companies(id) on delete cascade,
    year         int            not null,
    quarter      int            not null check (quarter between 1 and 4),
    kind         varchar(20)    not null check (kind in ('nondeductible','add_revenue','add_other','nontaxable','less_other','exempt','loss')),
    description  varchar(500)   not null,
    amount       numeric(18,2)  not null check (amount > 0),
    account      varchar(20),
    source       varchar(60),
    created_by   int,
    created_at   timestamptz    not null default now()
);
create index cit_adjustments_period_idx on cit_adjustments(company_id, year, quarter);
-- Một gợi ý (nguồn) chỉ được nhận một lần.
create unique index cit_adjustments_source_uq on cit_adjustments(company_id, source) where source is not null;

create table cit_losses (
    id          serial primary key,
    company_id  int            not null references companies(id) on delete cascade,
    loss_year   int            not null,
    amount      numeric(18,2)  not null check (amount > 0),
    note        varchar(300),
    unique (company_id, loss_year)
);
