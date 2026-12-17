-- =====================================================================
-- 275_shopfloor_mes2: điều hành xưởng, đợt 2.
--   * hrm_connections: kết nối HRM của đơn vị (địa chỉ, khoá API mã hoá) — kéo danh sách công nhân, gửi sản lượng sang lương sản phẩm.
--   * production_report_workers: thêm phần sản lượng của từng người (chia theo giờ có mặt), ngày, ca, mã công đoạn lương, trạng thái xác nhận,
--     lần gửi HRM; production_worker_output_history: mỗi lần sửa / xác nhận / điều chỉnh sau chốt kèm lý do.
--   * production_worker_output_voids: dòng đã gửi HRM mà báo cáo bị xoá — gửi lại số 0 để HRM bỏ.
--   * shopfloor_output_closes: tháng sản lượng đã chốt; trigger chặn thêm, xoá dòng sản lượng của tháng đã chốt.
--   * routing_operations.pay_code: mã công đoạn tính lương sản phẩm (trùng mã công đoạn ở HRM).
--   * fixed_assets.mold_*: khuôn, dụng cụ (tài sản hoặc công cụ dụng cụ) — số sản phẩm mỗi lần dập, tuổi thọ.
--     routing_operation_tools: khuôn dùng được cho công đoạn; shopfloor_tool_mounts: khuôn đang lắp ở trạm; production_report_tools: số lần dập.
--   * asset_auto_meters: chỉ số máy tự lấy từ xưởng (giờ chạy, số sản phẩm, số lần dập); asset_meter_readings.source = 'auto' do hệ thống ghi lại
--     mỗi khi báo cáo công đoạn đổi (hàm asset_auto_meter_rebuild).
--   * shopfloor_material_loads: lô vật tư nạp vào máy trong lượt làm (truy xuất tại máy).
-- =====================================================================

create table hrm_connections (
    company_id     int          primary key references companies(id) on delete cascade,
    base_url       varchar(300) not null,
    api_key_enc    text         not null,
    key_hint       varchar(12)  not null,
    sync_team      boolean      not null default true,
    send_when      varchar(10)  not null default 'closed' check (send_when in ('closed', 'confirmed')),
    last_sync_at   timestamptz,
    last_sync_note text,
    updated_by     int,
    updated_at     timestamptz  not null default now()
);

alter table shopfloor_workers add column hrm_synced_at timestamptz;

alter table routing_operations add column pay_code varchar(50);

-- ---------------- sản lượng từng người
alter table production_report_workers
    add column id           bigserial,
    add column work_date    date,
    add column shift_code   varchar(20),
    add column pay_code     varchar(50),
    add column qty          numeric(18,3) not null default 0 check (qty >= 0),
    add column defect_qty   numeric(18,3) not null default 0 check (defect_qty >= 0),
    add column status       varchar(10)   not null default 'draft' check (status in ('draft', 'confirmed')),
    add column confirmed_by int,
    add column confirmed_at timestamptz,
    add column edited       boolean       not null default false,
    add column sent_at      timestamptz,
    add column sent_hash    varchar(64),
    add column send_error   varchar(500);
alter table production_report_workers add constraint production_report_workers_id_key unique (id);
alter table production_report_workers add constraint production_report_workers_defect check (defect_qty <= qty);

-- Dòng đã có (đợt 1): chia số của báo cáo theo giờ từng người.
update production_report_workers w set work_date = r.report_date,
       qty = round((r.good_qty + r.scrap_qty + r.rework_qty) * w.hours / nullif(t.h, 0), 3),
       defect_qty = round((r.scrap_qty + r.rework_qty) * w.hours / nullif(t.h, 0), 3)
from production_operation_reports r, (select report_id, sum(hours) as h from production_report_workers group by report_id) t
where r.id = w.report_id and t.report_id = w.report_id and r.good_qty >= 0;
update production_report_workers w set work_date = r.report_date from production_operation_reports r where r.id = w.report_id and w.work_date is null;
alter table production_report_workers alter column work_date set not null;
create index ix_production_report_workers_date on production_report_workers(work_date);

create table production_worker_output_history (
    id         bigserial    primary key,
    line_id    bigint       not null references production_report_workers(id) on delete cascade,
    kind       varchar(12)  not null check (kind in ('edit', 'adjust', 'confirm', 'unconfirm')),
    old_qty    numeric(18,3), new_qty    numeric(18,3),
    old_defect numeric(18,3), new_defect numeric(18,3),
    old_hours  numeric(12,3), new_hours  numeric(12,3),
    reason     varchar(300),
    user_id    int,
    at         timestamptz  not null default now()
);
create index ix_production_worker_output_history_line on production_worker_output_history(line_id);

create table production_worker_output_voids (
    id          bigserial    primary key,
    company_id  int          not null references companies(id) on delete cascade,
    line_id     bigint       not null,
    work_date   date         not null,
    worker_code varchar(50)  not null,
    pay_code    varchar(50),
    voided_at   timestamptz  not null default now(),
    sent_at     timestamptz,
    send_error  varchar(500)
);

create table shopfloor_output_closes (
    company_id int         not null references companies(id) on delete cascade,
    month      date        not null check (extract(day from month) = 1),
    closed_by  int,
    closed_at  timestamptz not null default now(),
    primary key (company_id, month)
);

-- Tháng đã chốt: không thêm, không xoá dòng sản lượng (kể cả khi xoá báo cáo công đoạn); sửa số chỉ qua điều chỉnh có lý do ở màn sản lượng.
create or replace function production_report_workers_guard() returns trigger language plpgsql as $$
declare
    r record;
    c int;
begin
    r := case when tg_op = 'DELETE' then old else new end;
    select o.company_id into c from production_operation_reports p join production_orders o on o.id = p.order_id where p.id = r.report_id;
    if c is not null and exists(select 1 from shopfloor_output_closes x where x.company_id = c and x.month = date_trunc('month', r.work_date)::date) then
        raise exception using errcode = 'ER001',
            message = format('Tháng sản lượng %s đã chốt: không thêm, xoá được sản lượng của công nhân trong tháng này. Lập điều chỉnh ở Điều hành xưởng, thẻ Sản lượng công nhân.', to_char(r.work_date, 'MM/YYYY'));
    end if;
    if tg_op = 'DELETE' and old.sent_at is not null and c is not null then
        insert into production_worker_output_voids(company_id, line_id, work_date, worker_code, pay_code)
        select c, old.id, old.work_date, k.code, old.pay_code from shopfloor_workers k where k.id = old.worker_id;
    end if;
    return r;
end $$;
create trigger trg_production_report_workers_guard before insert or delete on production_report_workers for each row execute function production_report_workers_guard();

-- ---------------- khuôn, dụng cụ
alter table fixed_assets
    add column mold_cavities numeric(9,2) check (mold_cavities > 0),
    add column mold_life     numeric(14,0) check (mold_life > 0),
    add column mold_warn_pct int not null default 90 check (mold_warn_pct between 50 and 100);

create table routing_operation_tools (
    routing_operation_id int not null references routing_operations(id) on delete cascade,
    asset_id             int not null references fixed_assets(id),
    primary key (routing_operation_id, asset_id)
);

create table shopfloor_tool_mounts (
    id         bigserial   primary key,
    company_id int         not null references companies(id) on delete cascade,
    client_id  uuid        not null unique,
    asset_id   int         not null references fixed_assets(id),
    station_id int         not null references shopfloor_stations(id),
    mounted_at timestamptz not null,
    removed_at timestamptz,
    worker_id  int         references shopfloor_workers(id),
    check (removed_at is null or removed_at >= mounted_at)
);
create unique index ux_shopfloor_tool_mounts_open on shopfloor_tool_mounts(asset_id) where removed_at is null;

create table production_report_tools (
    report_id int           not null references production_operation_reports(id) on delete cascade,
    asset_id  int           not null references fixed_assets(id),
    shots     numeric(14,2) not null check (shots >= 0),
    primary key (report_id, asset_id)
);
create index ix_production_report_tools_asset on production_report_tools(asset_id);

-- ---------------- chỉ số máy tự lấy từ xưởng
create table asset_auto_meters (
    asset_id   int           not null references fixed_assets(id) on delete cascade,
    unit       varchar(30)   not null,
    source     varchar(10)   not null check (source in ('run_hours', 'output', 'shots')),
    base_date  date          not null,
    base_value numeric(18,2) not null default 0 check (base_value >= 0),
    created_by int,
    created_at timestamptz   not null default now(),
    primary key (asset_id, unit)
);
alter table asset_meter_readings add column source varchar(10) not null default 'manual' check (source in ('manual', 'auto'));

-- Ghi lại chỉ số tự động của một tài sản: mốc + cộng dồn theo ngày báo cáo (giờ máy, số làm, số lần dập) sau ngày mốc.
create or replace function asset_auto_meter_rebuild(p_asset int) returns void language plpgsql as $$
declare m record;
begin
    for m in select a.*, f.company_id from asset_auto_meters a join fixed_assets f on f.id = a.asset_id where a.asset_id = p_asset loop
        delete from asset_meter_readings where asset_id = m.asset_id and unit = m.unit and source = 'auto';
        insert into asset_meter_readings(company_id, asset_id, unit, reading_date, value, note, source)
        select m.company_id, m.asset_id, m.unit, d.day, m.base_value + sum(d.amount) over (order by d.day), 'Tự lấy từ báo cáo công đoạn', 'auto'
        from (
            select r.report_date as day, sum(case m.source when 'run_hours' then r.machine_hours else r.good_qty + r.scrap_qty + r.rework_qty end) as amount
            from production_operation_reports r
            where m.source in ('run_hours', 'output') and r.asset_id = m.asset_id and r.report_date > m.base_date and r.qc_check_id is null
            group by r.report_date
            union all
            select r.report_date, sum(t.shots) from production_report_tools t join production_operation_reports r on r.id = t.report_id
            where m.source = 'shots' and t.asset_id = m.asset_id and r.report_date > m.base_date
            group by r.report_date
        ) d where d.amount <> 0;
    end loop;
end $$;

create or replace function asset_auto_meter_report() returns trigger language plpgsql as $$
begin
    if tg_op in ('UPDATE', 'DELETE') and old.asset_id is not null then perform asset_auto_meter_rebuild(old.asset_id); end if;
    if tg_op in ('INSERT', 'UPDATE') and new.asset_id is not null and (tg_op = 'INSERT' or new.asset_id is distinct from old.asset_id) then perform asset_auto_meter_rebuild(new.asset_id); end if;
    return null;
end $$;
create trigger trg_asset_auto_meter_report after insert or update of asset_id, report_date, good_qty, scrap_qty, rework_qty, machine_hours or delete on production_operation_reports
    for each row execute function asset_auto_meter_report();
create trigger trg_asset_auto_meter_tools after insert or update or delete on production_report_tools for each row execute function asset_auto_meter_report();

-- ---------------- lô vật tư nạp vào máy
create table shopfloor_material_loads (
    id           bigserial     primary key,
    company_id   int           not null references companies(id) on delete cascade,
    client_id    uuid          not null unique,
    run_id       int           not null references shopfloor_runs(id) on delete cascade,
    station_id   int           not null references shopfloor_stations(id),
    operation_id int           not null references production_order_operations(id) on delete cascade,
    item_id      int           not null references items(id),
    lot_no       varchar(60)   not null,
    quantity     numeric(18,3) check (quantity > 0),
    loaded_at    timestamptz   not null,
    worker_id    int           references shopfloor_workers(id),
    issued       boolean       not null default true
);
create index ix_shopfloor_material_loads_lot on shopfloor_material_loads(company_id, item_id, lot_no);
create index ix_shopfloor_material_loads_run on shopfloor_material_loads(run_id);

create trigger trg_change_log after insert or update or delete on hrm_connections for each row execute function erp_change_log('company_id', '', '');
create trigger trg_change_log after insert or update or delete on asset_auto_meters for each row execute function erp_change_log('asset_id', '', '');

-- Công đoạn của quy trình ứng với công đoạn của lệnh (cùng thành phẩm, cùng số thứ tự; quy trình riêng nhà máy của lệnh trước, rồi quy trình chung).
create or replace function order_op_routing(p_op int) returns int language sql stable as $$
    select ro.id from production_order_operations p join production_orders o on o.id = p.order_id join production_order_lines l on l.id = p.line_id
    join routing_operations ro on ro.company_id = o.company_id and ro.item_id = l.item_id and ro.seq = p.seq and (ro.plant_id = o.plant_id or ro.plant_id is null)
    where p.id = p_op order by ro.plant_id nulls last limit 1
$$;
