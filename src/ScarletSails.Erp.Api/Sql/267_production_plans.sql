-- =====================================================================
-- 267_production_plans: kế hoạch sản xuất tổng thể theo tuần / tháng.
--   production_plans: khoảng ngày, cách chia kỳ, kho (trống = mọi kho) — giữ nguyên sau khi lập; mỗi lần sửa kế hoạch đã chốt là một bản mới.
--   production_plan_versions: draft (đang soạn), pending (chờ duyệt), active (đang dùng), replaced (bản cũ). Mỗi kế hoạch tối đa một bản
--   đang dùng và một bản đang soạn / chờ duyệt. Hoạch định vật tư chỉ lấy bản đang dùng của kế hoạch chưa ngừng.
--   production_plan_lines: số sản xuất từng mặt hàng × kỳ (period_start = ngày đầu kỳ, kỳ đầu / cuối cắt theo khoảng ngày của kế hoạch).
--   production_order_lines.plan_id + plan_period: dòng lệnh sản xuất lập từ ô kế hoạch; tính phần đã ra lệnh, đã hoàn thành.
--   mrp_planned_orders.plan_id + plan_period: lệnh dự kiến lấy từ kế hoạch chốt.
-- =====================================================================

create table production_plans (
    id            serial primary key,
    company_id    int          not null references companies(id) on delete cascade,
    name          varchar(200) not null,
    from_date     date         not null,
    to_date       date         not null,
    bucket        varchar(5)   not null check (bucket in ('week', 'month')),
    warehouse_id  int          references warehouses(id),
    stopped_at    timestamptz,
    stopped_by    int,
    stop_reason   varchar(500),
    created_by    int,
    created_at    timestamptz  not null default now(),
    check (to_date >= from_date)
);
create index ix_production_plans_company on production_plans (company_id, from_date);

create table production_plan_versions (
    id           serial primary key,
    company_id   int          not null references companies(id) on delete cascade,
    plan_id      int          not null references production_plans(id) on delete cascade,
    version_no   int          not null,
    status       varchar(10)  not null default 'draft' check (status in ('draft', 'pending', 'active', 'replaced')),
    reason       varchar(500),
    reject_note  varchar(500),
    created_by   int,
    created_at   timestamptz  not null default now(),
    approved_by  int,
    approved_at  timestamptz,
    unique (plan_id, version_no)
);
create unique index ux_production_plan_active on production_plan_versions (plan_id) where status = 'active';
create unique index ux_production_plan_draft on production_plan_versions (plan_id) where status in ('draft', 'pending');
create index ix_production_plan_versions_company on production_plan_versions (company_id, status);

create table production_plan_lines (
    version_id    int           not null references production_plan_versions(id) on delete cascade,
    item_id       int           not null references items(id),
    period_start  date          not null,
    quantity      numeric(18,3) not null default 0 check (quantity >= 0),
    primary key (version_id, item_id, period_start)
);
create index ix_production_plan_lines_item on production_plan_lines (item_id);

alter table production_order_lines add column plan_id int references production_plans(id) on delete set null;
alter table production_order_lines add column plan_period date;
create index ix_production_order_lines_plan on production_order_lines (plan_id) where plan_id is not null;

alter table mrp_planned_orders add column plan_id int references production_plans(id) on delete set null;
alter table mrp_planned_orders add column plan_period date;

-- Kế hoạch sản xuất chốt xong phải có người khác duyệt mới dùng (mặc định không).
alter table company_settings add column plan_approval boolean not null default false;

-- Phần đã ra lệnh của từng ô kế hoạch: lệnh huỷ không tính; lệnh đã kết thúc chỉ tính số đã hoàn thành (phần thiếu được ra lệnh lại).
create view production_plan_orders as
select l.plan_id, l.item_id, l.plan_period as period_start, o.id as order_id, o.company_id, o.code, o.status, o.order_date, o.due_date, l.quantity, c.completed,
       case o.status when 'cancelled' then 0 when 'done' then least(l.quantity, c.completed) else l.quantity end as ordered
from production_order_lines l join production_orders o on o.id = l.order_id
cross join lateral (select coalesce(sum(pc.quantity), 0) as completed from production_completions pc where pc.line_id = l.id) c
where l.plan_id is not null;

create trigger trg_change_log after insert or update or delete on production_plans for each row execute function erp_change_log('id', '', '');
create trigger trg_change_log after insert or update or delete on production_plan_versions for each row execute function erp_change_log('id', 'plan_id', 'production_plans');
