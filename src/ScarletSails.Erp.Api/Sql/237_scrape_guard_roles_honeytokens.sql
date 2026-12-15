-- Chống quét dữ liệu nâng cao (239): ngưỡng riêng theo vai trò (tốc độ gọi, hạn mức xuất) và bản ghi mồi (honeytoken) — mở / tra cứu bản ghi mồi là dấu hiệu dò dữ liệu.
alter table scrape_guard_settings add column if not exists honey_end_session boolean not null default false;
comment on column scrape_guard_settings.honey_end_session is 'Mở bản ghi mồi thì kết thúc phiên đăng nhập ngay (lý do scrape); tắt = chỉ ghi sự kiện + email';

create table if not exists scrape_role_limits (
    role_id               int          primary key references roles(id) on delete cascade,
    user_per_minute       int          check (user_per_minute between 0 and 100000),
    export_rows_per_day   int          check (export_rows_per_day between 0 and 100000000),
    export_files_per_day  int          check (export_files_per_day between 0 and 100000),
    updated_at            timestamptz  not null default now(),
    updated_by            int          references users(id) on delete set null
);
comment on table scrape_role_limits is 'Ngưỡng chống quét riêng theo vai trò; cột null = dùng mức chung của scrape_guard_settings, 0 = không giới hạn';

create table if not exists scrape_honeytokens (
    id          serial        primary key,
    company_id  int           not null references companies(id) on delete cascade,
    entity      varchar(20)   not null check (entity in ('partner', 'item', 'lead')),
    entity_id   int           not null,
    note        varchar(300),
    created_at  timestamptz   not null default now(),
    created_by  int           references users(id) on delete set null,
    unique (entity, entity_id)
);
comment on table scrape_honeytokens is 'Bản ghi mồi: đối tượng / mặt hàng / khách tiềm năng không ai cần mở — mở chi tiết hoặc tra cứu theo mã của bản ghi này thì ghi sự kiện honeytoken';

alter table scrape_events drop constraint if exists scrape_events_kind_check;
alter table scrape_events add constraint scrape_events_kind_check
    check (kind in ('rate_user', 'rate_ip', 'read_volume', 'detail_scan', 'bot', 'export_quota', 'honeytoken'));
