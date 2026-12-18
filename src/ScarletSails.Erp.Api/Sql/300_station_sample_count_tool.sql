-- =====================================================================
-- 300_station_sample_count_tool: đo tại trạm theo số sản phẩm và sau thay dao (điểm kiểm theo số lượng, theo sự kiện).
--   * routing_operations.sample_every_qty: đo mỗi N sản phẩm theo bộ đếm máy của trạm (machine_links; trạm không nối máy thì không nhắc theo số).
--     sample_tool_change: sau mỗi lần thay dao / dụng cụ cắt (không phải khuôn đã quản lý) trong lượt phải đo đạt trước khi kết thúc lượt.
--   * shopfloor_tool_changes: lần thay dao tại trạm — dao gì, vì sao (mòn, gãy, định kỳ, khác), lượt đang làm, người thay.
--   * qc_station_samples: kind thêm 'count' (theo số sản phẩm), 'tool' (sau thay dao); counter_qty = số máy đếm trong lượt lúc đo; tool_change_id = lần thay dao được đo.
-- =====================================================================
alter table routing_operations
    add column sample_every_qty   numeric(14,3) check (sample_every_qty > 0),
    add column sample_tool_change boolean not null default false,
    drop constraint routing_operations_sample,
    add constraint routing_operations_sample check (sample_plan_id is not null
        or (not sample_first and sample_minutes is null and not sample_at_finish and sample_every_qty is null and not sample_tool_change));

create table shopfloor_tool_changes (
    id         bigserial    primary key,
    company_id int          not null references companies(id) on delete cascade,
    client_id  uuid         not null unique,
    station_id int          not null references shopfloor_stations(id) on delete cascade,
    run_id     int          references shopfloor_runs(id) on delete set null,
    at         timestamptz  not null,
    tool       varchar(100) not null,
    reason     varchar(10)  not null check (reason in ('wear', 'break', 'planned', 'other')),
    worker_id  int          references shopfloor_workers(id),
    note       varchar(300),
    created_at timestamptz  not null default now()
);
create index ix_shopfloor_tool_changes_station on shopfloor_tool_changes (station_id, at);
create index ix_shopfloor_tool_changes_run on shopfloor_tool_changes (run_id) where run_id is not null;

alter table qc_station_samples
    drop constraint qc_station_samples_kind_check,
    add constraint qc_station_samples_kind_check check (kind in ('first', 'periodic', 'finish', 'adhoc', 'count', 'tool')),
    add column counter_qty    numeric(14,3),
    add column tool_change_id bigint references shopfloor_tool_changes(id) on delete set null;
