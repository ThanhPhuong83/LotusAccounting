-- =====================================================================
-- 285_station_samples: đo kiểm tại trạm xưởng.
--   * routing_operations: kế hoạch đo tại trạm (kế hoạch kiểm dùng tại công đoạn) và lúc đo — sản phẩm đầu (bắt buộc đạt trước khi kết thúc lượt,
--     đo lại sau mỗi lần lắp khuôn trong lượt), định kỳ mỗi N phút (trạm nhắc), khi kết thúc lượt (bắt buộc ghi). Trạm tra quy trình của công đoạn
--     qua order_op_routing.
--   * qc_station_samples (+ _results, _values): mỗi lần đo một phiếu, chụp chỉ tiêu của kế hoạch lúc đo; không chặn số lượng của công đoạn
--     (khác phiếu kiểm công đoạn qc_checks). Biểu đồ kiểm soát và điểm bất thường đọc thêm nguồn này.
-- =====================================================================
alter table routing_operations
    add column sample_plan_id   int references qc_plans(id) on delete set null,
    add column sample_first     boolean not null default false,
    add column sample_minutes   int check (sample_minutes between 5 and 1440),
    add column sample_at_finish boolean not null default false,
    add constraint routing_operations_sample check (sample_plan_id is not null or (not sample_first and sample_minutes is null and not sample_at_finish));

create table qc_station_samples (
    id            serial        primary key,
    company_id    int           not null references companies(id) on delete cascade,
    sample_no     varchar(30)   not null,
    client_id     uuid          not null unique,
    station_id    int           not null references shopfloor_stations(id),
    run_id        int           references shopfloor_runs(id) on delete set null,
    order_id      int           not null references production_orders(id) on delete cascade,
    operation_id  int           not null references production_order_operations(id) on delete cascade,
    item_id       int           not null references items(id),
    plan_id       int           references qc_plans(id) on delete set null,
    kind          varchar(8)    not null check (kind in ('first', 'periodic', 'finish', 'adhoc')),
    at            timestamptz   not null,
    sample_date   date          not null,
    worker_id     int           references shopfloor_workers(id),
    passed        boolean       not null,
    note          varchar(500),
    created_at    timestamptz   not null default now(),
    unique (company_id, sample_no)
);
create index ix_qc_station_samples_run on qc_station_samples (run_id) where run_id is not null;
create index ix_qc_station_samples_plan on qc_station_samples (company_id, plan_id, sample_date);

create table qc_station_sample_results (
    sample_id     int           not null references qc_station_samples(id) on delete cascade,
    seq           int           not null,
    name          varchar(200)  not null,
    kind          varchar(8)    not null check (kind in ('check', 'measure')),
    unit          varchar(30),
    min_value     numeric(18,6),
    max_value     numeric(18,6),
    method        text,
    subgroup_size int           not null default 1 check (subgroup_size between 1 and 25),
    measured      numeric(18,6),
    passed        boolean       not null,
    note          text,
    primary key (sample_id, seq)
);

create table qc_station_sample_values (
    sample_id int           not null,
    seq       int           not null,
    idx       int           not null check (idx between 1 and 25),
    value     numeric(18,6) not null,
    primary key (sample_id, seq, idx),
    foreign key (sample_id, seq) references qc_station_sample_results(sample_id, seq) on delete cascade
);

alter table qc_spc_signals
    add column sample_id int references qc_station_samples(id) on delete cascade,
    drop constraint qc_spc_signals_check,
    add constraint qc_spc_signals_doc check (num_nonnulls(inspection_id, check_id, sample_id) = 1);
create unique index ux_qc_spc_signals_sample on qc_spc_signals (sample_id, criterion) where sample_id is not null;
