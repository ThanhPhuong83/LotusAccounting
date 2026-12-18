-- =====================================================================
-- 294_qc_defect_counts: biểu đồ kiểm soát số khuyết tật c / u (TCVN 9945-2:2013 / ISO 7870-2).
--   * qc_plans.count_defects: kế hoạch ghi số khuyết tật (sự không phù hợp) tìm thấy trong mẫu; defect_unit: tên đơn vị kiểm (vd. m², cuộn) — trống = theo cỡ mẫu.
--   * qc_inspections / qc_checks: nonconformities = tổng số khuyết tật trong mẫu, inspected_units = số đơn vị kiểm (mặc định bằng cỡ mẫu).
--   * qc_defect_counts: số khuyết tật theo loại (danh mục lý do hỏng) của phiếu kiểm; có dòng thì tổng = cộng các dòng.
--   * qc_spc_limits: thêm biểu đồ c (số khuyết tật, cỡ mẫu không đổi) và u (số khuyết tật trên một đơn vị, cỡ mẫu thay đổi); như biểu đồ p,
--     chỉ lưu đường tâm (giới hạn tính theo cỡ mẫu từng lô), chỉ tiêu để trống.
--   * qc_spc_signals.chart: biểu đồ thuộc tính của điểm bất thường (p, c, u; trống = chỉ tiêu định lượng) — một phiếu kiểm có thể vi phạm cả p và c.
-- =====================================================================
alter table qc_plans
    add column count_defects boolean not null default false,
    add column defect_unit varchar(30);

alter table qc_inspections
    add column nonconformities int check (nonconformities >= 0),
    add column inspected_units numeric(18,3) check (inspected_units > 0);
alter table qc_checks
    add column nonconformities int check (nonconformities >= 0),
    add column inspected_units numeric(18,3) check (inspected_units > 0);

create table qc_defect_counts (
    id            serial primary key,
    inspection_id int    references qc_inspections(id) on delete cascade,
    check_id      int    references qc_checks(id) on delete cascade,
    reason_id     int    not null references defect_reasons(id),
    count         int    not null check (count > 0),
    check (num_nonnulls(inspection_id, check_id) = 1)
);
create unique index ux_qc_defect_counts_insp on qc_defect_counts (inspection_id, reason_id) where inspection_id is not null;
create unique index ux_qc_defect_counts_check on qc_defect_counts (check_id, reason_id) where check_id is not null;
create index ix_qc_defect_counts_reason on qc_defect_counts (reason_id);

alter table qc_spc_limits
    drop constraint qc_spc_limits_chart_check,
    drop constraint qc_spc_limits_check,
    drop constraint qc_spc_limits_check1,
    drop constraint qc_spc_limits_check2,
    add constraint qc_spc_limits_chart_check check (chart in ('i_mr', 'xbar_r', 'xbar_s', 'p', 'c', 'u')),
    add constraint qc_spc_limits_attr_criterion check ((chart in ('p', 'c', 'u')) = (criterion = '')),
    add constraint qc_spc_limits_attr_subgroup check ((chart in ('p', 'c', 'u')) = (subgroup_size is null)),
    add constraint qc_spc_limits_var_limits check (chart in ('p', 'c', 'u')
        or (ucl is not null and lcl is not null and disp_center is not null and disp_ucl is not null and disp_lcl is not null and sigma is not null));

alter table qc_spc_signals add column chart varchar(1) check (chart in ('p', 'c', 'u'));
update qc_spc_signals set chart = 'p' where criterion = '';
alter table qc_spc_signals add constraint qc_spc_signals_attr check ((chart is not null) = (criterion = ''));
drop index ux_qc_spc_signals_insp;
drop index ux_qc_spc_signals_check;
create unique index ux_qc_spc_signals_insp on qc_spc_signals (inspection_id, criterion, coalesce(chart, '')) where inspection_id is not null;
create unique index ux_qc_spc_signals_check on qc_spc_signals (check_id, criterion, coalesce(chart, '')) where check_id is not null;

