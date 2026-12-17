-- =====================================================================
-- 284_qc_spc_signals: điểm bất thường trên biểu đồ kiểm soát.
--   Ghi kết quả phiếu kiểm mà nhóm con thuộc một bộ giới hạn đã chốt (qc_spc_limits) và vi phạm phép kiểm của bộ đó (hoặc độ phân tán
--   ngoài giới hạn) thì lập một dòng; kết quả sửa lại hết vi phạm thì dòng bị xoá. Người kiểm ghi nhóm nguyên nhân (6M theo biểu đồ
--   nhân quả: con người, máy móc, nguyên vật liệu, phương pháp, đo lường, môi trường), nguyên nhân, hành động khắc phục, có thể gắn
--   phiếu không phù hợp, rồi đóng. Mặc định cột tests của qc_spc_limits đổi theo phép kiểm bật sẵn 1, 2, 5, 6.
-- =====================================================================
alter table qc_spc_limits alter column tests set default '{1,2,5,6}';

create table qc_spc_signals (
    id             serial        primary key,
    company_id     int           not null references companies(id) on delete cascade,
    plan_id        int           not null references qc_plans(id) on delete cascade,
    criterion      varchar(200)  not null default '',
    item_id        int           not null references items(id) on delete cascade,
    inspection_id  int           references qc_inspections(id) on delete cascade,
    check_id       int           references qc_checks(id) on delete cascade,
    subgroup_date  date          not null,
    value          numeric(24,10) not null,
    tests          smallint[]    not null default '{}',
    disp_out       boolean       not null default false,
    limit_id       int           references qc_spc_limits(id) on delete set null,
    detected_at    timestamptz   not null default now(),
    status         varchar(6)    not null default 'open' check (status in ('open', 'closed')),
    cause_group    varchar(12)   check (cause_group in ('man', 'machine', 'material', 'method', 'measurement', 'environment')),
    cause          varchar(1000),
    action         varchar(1000),
    ncr_id         int           references ncrs(id) on delete set null,
    updated_by     int,
    updated_at     timestamptz,
    closed_by      int,
    closed_at      timestamptz,
    check (num_nonnulls(inspection_id, check_id) = 1),
    check (cardinality(tests) > 0 or disp_out),
    check ((status = 'closed') = (closed_at is not null)),
    check (status = 'open' or (cause_group is not null and cause is not null and action is not null))
);
create unique index ux_qc_spc_signals_insp on qc_spc_signals (inspection_id, criterion) where inspection_id is not null;
create unique index ux_qc_spc_signals_check on qc_spc_signals (check_id, criterion) where check_id is not null;
create index ix_qc_spc_signals_status on qc_spc_signals (company_id, status);
