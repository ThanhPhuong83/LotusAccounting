-- =====================================================================
-- 160_maintenance: bảo trì thiết bị nội bộ (TSCĐ, CCDC đang theo dõi trên danh mục tài sản).
--   * Chỉ số sử dụng (giờ máy, km, sản phẩm…): ghi theo ngày cho từng tài sản × đơn vị đo, không giảm theo thời gian.
--   * Kế hoạch bảo trì: chu kỳ theo ngày / tháng và / hoặc theo chỉ số sử dụng (đến trước điều kiện nào thì đến hạn), báo trước theo số ngày / chỉ số;
--     mốc kế tiếp tính từ lần hoàn thành gần nhất (ngày, chỉ số thực tế) — chưa có thì từ mốc bắt đầu của kế hoạch.
--   * Lệnh bảo trì theo loại: thường xuyên / sửa chữa nhỏ (chi phí vào thẳng TK chi phí của tài sản), sửa chữa lớn (tập hợp TK sửa chữa lớn,
--     hoàn thành kết chuyển vào chi phí hoặc chi phí trả trước phân bổ nhiều kỳ), nâng cấp (tập hợp TK sửa chữa lớn, hoàn thành tăng nguyên giá TSCĐ,
--     khấu hao lại theo số tháng còn lại). Sửa chữa lớn / nâng cấp chỉ cho TSCĐ.
--   * Chi phí lệnh: chứng từ gắn lệnh (phiếu xuất vật tư, hoá đơn mua dịch vụ, phiếu chi / báo nợ / phiếu kế toán) hạch toán Nợ TK tập hợp của lệnh
--     + dòng chi phí khác trên lệnh (nhân công nội bộ…) lập một phiếu kế toán khi hoàn thành. Thời gian dừng máy.
-- =====================================================================

alter table company_settings add column if not exists maintenance_wip_account varchar(20) not null default '2413';
alter table company_settings add column if not exists maintenance_prepaid_account varchar(20) not null default '242';

create table if not exists asset_meter_readings (
    id           bigserial primary key,
    company_id   int           not null references companies(id) on delete cascade,
    asset_id     int           not null references fixed_assets(id),
    unit         varchar(30)   not null,
    reading_date date          not null,
    value        numeric(18,2) not null check (value >= 0),
    note         text,
    created_by   int,
    created_at   timestamptz   not null default now(),
    unique (asset_id, unit, reading_date)
);

create table if not exists maintenance_plans (
    id              serial primary key,
    company_id      int           not null references companies(id) on delete cascade,
    code            varchar(40)   not null,
    name            varchar(300)  not null,
    asset_id        int           not null references fixed_assets(id),
    kind            varchar(10)   not null default 'routine' check (kind in ('routine', 'major', 'upgrade')),
    interval_days   int           check (interval_days > 0),
    interval_months int           check (interval_months > 0),
    meter_unit      varchar(30),
    meter_interval  numeric(18,2) check (meter_interval > 0),
    warn_days       int           not null default 0 check (warn_days >= 0),
    warn_meter      numeric(18,2) not null default 0 check (warn_meter >= 0),
    start_date      date          not null,
    start_meter     numeric(18,2),
    task            text,
    estimate        numeric(18,2) not null default 0 check (estimate >= 0),
    is_active       boolean       not null default true,
    created_by      int,
    created_at      timestamptz   not null default now(),
    updated_by      int,
    updated_at      timestamptz,
    unique (company_id, code),
    check (interval_days is null or interval_months is null),
    check (interval_days is not null or interval_months is not null or meter_interval is not null),
    check ((meter_unit is null) = (meter_interval is null))
);

create table if not exists maintenance_orders (
    id                  serial primary key,
    company_id          int           not null references companies(id) on delete cascade,
    order_no            varchar(20)   not null,
    order_date          date          not null,
    asset_id            int           not null references fixed_assets(id),
    plan_id             int           references maintenance_plans(id),
    kind                varchar(10)   not null check (kind in ('routine', 'major', 'upgrade')),
    description         text          not null,
    planned_date        date,
    estimate            numeric(18,2) not null default 0 check (estimate >= 0),
    expense_account     varchar(20)   not null,   -- TK chi phí (thường xuyên: tập hợp thẳng; sửa chữa lớn: kết chuyển / phân bổ vào)
    wip_account         varchar(20),              -- TK tập hợp chi phí sửa chữa lớn / nâng cấp (chụp từ tuỳ chọn lúc lập lệnh)
    job_id              int references jobs(id),
    performer           varchar(300),             -- tổ / người thực hiện, đơn vị thuê ngoài
    status              varchar(10)   not null default 'open' check (status in ('open', 'done', 'cancelled')),
    downtime_start      timestamp,
    downtime_end        timestamp,
    completed_date      date,
    completed_meter     numeric(18,2),
    result_note         text,
    treatment           varchar(10)   check (treatment in ('expense', 'prepaid')),   -- sửa chữa lớn
    prepaid_months      int           check (prepaid_months between 1 and 1200),
    remaining_months    int           check (remaining_months between 1 and 1200),  -- nâng cấp: số tháng khấu hao còn lại
    actual_cost         numeric(18,2),            -- chốt khi hoàn thành
    completion_voucher_id bigint      references vouchers(id) on delete set null,
    prepaid_asset_id    int           references fixed_assets(id),
    cancel_reason       text,
    created_by          int,
    created_at          timestamptz   not null default now(),
    updated_by          int,
    updated_at          timestamptz,
    completed_by        int,
    completed_at        timestamptz,
    unique (company_id, order_no),
    check (downtime_end is null or downtime_start is not null),
    check (downtime_end is null or downtime_end >= downtime_start)
);
create index if not exists ix_maintenance_orders_asset on maintenance_orders(asset_id, status);
create index if not exists ix_maintenance_orders_plan on maintenance_orders(plan_id) where plan_id is not null;

create table if not exists maintenance_order_costs (
    id              bigserial primary key,
    order_id        int           not null references maintenance_orders(id) on delete cascade,
    line_no         int           not null,
    description     text          not null,
    credit_account  varchar(20)   not null,
    partner_id      int           references partners(id),
    amount          numeric(18,2) not null check (amount > 0),
    unique (order_id, line_no)
);

alter table vouchers add column if not exists maintenance_order_id int references maintenance_orders(id);
create index if not exists ix_vouchers_maintenance_order on vouchers(maintenance_order_id) where maintenance_order_id is not null;

-- Lần tăng nguyên giá do nâng cấp / CCDC chi phí sửa chữa lớn chờ phân bổ do lệnh bảo trì lập: chỉ huỷ bằng huỷ hoàn thành lệnh.
alter table asset_revaluations add column if not exists maintenance_order_id int references maintenance_orders(id);
alter table fixed_assets add column if not exists maintenance_order_id int references maintenance_orders(id);
