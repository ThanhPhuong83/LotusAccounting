-- Tài sản: biên bản kiểm kê tài sản cố định / công cụ dụng cụ (đối chiếu sổ với thực tế: còn dùng, hỏng, không dùng, mất).
create table asset_counts (
    id          serial primary key,
    company_id  int           not null references companies(id) on delete cascade,
    count_no    varchar(30)   not null,
    count_date  date          not null,
    kind        varchar(10)   not null check (kind in ('fixed','tool')),
    department  varchar(150),
    description text,
    members     text,
    status      varchar(10)   not null default 'draft' check (status in ('draft','done')),
    created_by  int,
    created_at  timestamptz   not null default now(),
    updated_by  int,
    updated_at  timestamptz,
    unique (company_id, count_no)
);

create table asset_count_lines (
    id        bigserial primary key,
    count_id  int           not null references asset_counts(id) on delete cascade,
    asset_id  int           not null references fixed_assets(id) on delete cascade,
    status    varchar(10)   check (status in ('ok','damaged','unused','missing')),
    location  varchar(200),
    note      text,
    unique (count_id, asset_id)
);
