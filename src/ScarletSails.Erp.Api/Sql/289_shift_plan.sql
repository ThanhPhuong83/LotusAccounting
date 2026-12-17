-- =====================================================================
-- 289_shift_plan: xếp giờ, ca từ lịch ngày (269) và ca của trung tâm (274, 280).
--   production_operation_slots: các đoạn giờ của công đoạn trong ca (giờ Việt Nam lưu timestamptz), số máy chiếm.
--   production_order_operations.planned_start_at / planned_end_at: giờ bắt đầu / xong dự kiến; shift_spill: không vừa ca của các ngày lịch ngày đã định.
--   company_settings.shift_plan_at: lần xếp giờ, ca gần nhất.
-- =====================================================================
alter table production_order_operations
    add column planned_start_at timestamptz,
    add column planned_end_at   timestamptz,
    add column shift_spill      boolean not null default false;

create table production_operation_slots (
    id           bigserial   primary key,
    operation_id int         not null references production_order_operations(id) on delete cascade,
    start_at     timestamptz not null,
    end_at       timestamptz not null,
    shift_code   varchar(20) not null,
    lanes        int         not null check (lanes >= 1),
    check (end_at > start_at)
);
create index ix_production_operation_slots_op on production_operation_slots (operation_id);
create index ix_production_operation_slots_start on production_operation_slots (start_at);

alter table company_settings add column shift_plan_at timestamptz;
