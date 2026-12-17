-- =====================================================================
-- 281_qc_sampling: kiểm theo lô lấy mẫu định tính (TCVN 7790-1:2007 / ISO 2859-1:1999, lấy mẫu một lần).
--   * qc_plans.aql, inspection_level, switching: giới hạn chất lượng chấp nhận (% đơn vị không phù hợp), mức kiểm, có áp dụng quy tắc chuyển đổi.
--   * qc_inspections, qc_checks: phương án đã áp (chữ mã, mức độ kiểm, cỡ mẫu, Ac, Re hoặc kiểm 100%), số đơn vị không phù hợp trong mẫu.
--   * qc_level_events: quyết định của người có thẩm quyền về mức độ kiểm (cho kiểm giảm, về kiểm thường, cho kiểm lại sau khi ngừng).
--     Mức độ kiểm hiện tại không lưu sẵn: tính lại từ các lô đã kết luận và các quyết định, theo từng (kế hoạch, mặt hàng, nhà cung cấp).
-- =====================================================================
alter table qc_plans
    add column aql numeric(6,3) check (aql in (0.010, 0.015, 0.025, 0.040, 0.065, 0.10, 0.15, 0.25, 0.40, 0.65, 1.0, 1.5, 2.5, 4.0, 6.5, 10)),
    add column inspection_level varchar(3) check (inspection_level in ('S-1', 'S-2', 'S-3', 'S-4', 'I', 'II', 'III')),
    add column switching boolean not null default true,
    add constraint qc_plans_aql_level check ((aql is null) = (inspection_level is null));

alter table qc_inspections
    add column aql            numeric(6,3),
    add column sample_letter  char(1),
    add column severity       varchar(10) check (severity in ('normal', 'tightened', 'reduced')),
    add column ac             int,
    add column re             int,
    add column full_inspection boolean not null default false,
    add column defectives     int check (defectives >= 0);

alter table qc_checks
    add column aql            numeric(6,3),
    add column sample_letter  char(1),
    add column severity       varchar(10) check (severity in ('normal', 'tightened', 'reduced')),
    add column ac             int,
    add column re             int,
    add column full_inspection boolean not null default false,
    add column defectives     int check (defectives >= 0);

create table qc_level_events (
    id         serial       primary key,
    company_id int          not null references companies(id) on delete cascade,
    plan_id    int          not null references qc_plans(id) on delete cascade,
    item_id    int          not null references items(id) on delete cascade,
    partner_id int          references partners(id) on delete cascade,
    kind       varchar(10)  not null check (kind in ('reduced', 'normal', 'resume')),
    at         timestamptz  not null default now(),
    reason     varchar(500) not null,
    user_id    int
);
create index ix_qc_level_events_stream on qc_level_events(plan_id, item_id, partner_id);
