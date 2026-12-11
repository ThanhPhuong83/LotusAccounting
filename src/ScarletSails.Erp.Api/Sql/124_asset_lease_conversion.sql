-- 124: chuyển TSCĐ thuê tài chính (212x / 2142x) thành TSCĐ sở hữu (211x / 2141x) khi hết hạn thuê, được chuyển giao quyền sở hữu.
-- Chứng từ TS: Nợ 211x / Có 212x nguyên giá; Nợ 2142x / Có 2141x hao mòn luỹ kế; giá mua lại (nếu có) Nợ 211x / Có 111, 112, 331 — tăng nguyên giá
-- (ghi kèm một dòng asset_revaluations conversion_id để khấu hao phần tăng trong số tháng còn lại).
create table if not exists asset_conversions (
    id                bigserial primary key,
    asset_id          int           not null references fixed_assets(id) on delete cascade,
    month             date          not null,            -- ngày 01 của tháng chuyển (khấu hao từ tháng này ghi Có TK hao mòn mới)
    conversion_date   date          not null,
    old_asset_account varchar(20)   not null,
    old_dep_account   varchar(20)   not null,
    new_asset_account varchar(20)   not null,
    new_dep_account   varchar(20)   not null,
    cost              numeric(18,2) not null,
    accumulated       numeric(18,2) not null,
    extra_cost        numeric(18,2) not null default 0,
    extra_account     varchar(20),
    partner_id        int references partners(id),
    voucher_id        bigint references vouchers(id) on delete set null,
    reason            text,
    created_by        int,
    created_at        timestamptz   not null default now()
);
create index if not exists ix_asset_conversions_asset on asset_conversions (asset_id, month);
alter table asset_revaluations add column if not exists conversion_id bigint references asset_conversions(id) on delete cascade;
