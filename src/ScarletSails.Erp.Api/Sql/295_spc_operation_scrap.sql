-- =====================================================================
-- 295_spc_operation_scrap: biểu đồ p tỷ lệ không phù hợp từ báo cáo công đoạn (TCVN 9945-2:2013 / ISO 7870-2).
--   * Nhóm con = một trung tâm công việc × một ngày báo cáo: cỡ mẫu = đạt + hỏng + cần làm lại của lần làm đầu, số không phù hợp = hỏng + cần làm lại
--     (gồm dòng điều chỉnh do kết luận kiểm công đoạn; không tính báo cáo làm lại, lệnh làm lại).
--   * qc_spc_limits.work_center_id: bộ giới hạn chốt cho trung tâm (item_id trống) hoặc trung tâm × sản phẩm — khi đó không có kế hoạch kiểm, biểu đồ p, chỉ tiêu trống.
--   * qc_spc_signals.work_center_id: điểm bất thường của một ngày ở trung tâm (item_id = sản phẩm khi bộ giới hạn theo sản phẩm, trống = cả trung tâm),
--     xét lại khi lưu / xoá báo cáo công đoạn, kết luận / huỷ kết luận kiểm công đoạn.
-- =====================================================================
alter table qc_spc_limits
    alter column plan_id drop not null,
    add column work_center_id int references work_centers(id) on delete cascade,
    add constraint qc_spc_limits_source check (num_nonnulls(plan_id, work_center_id) = 1),
    add constraint qc_spc_limits_wc_p check (work_center_id is null or (chart = 'p' and criterion = ''));
create unique index ux_qc_spc_limits_wc on qc_spc_limits (work_center_id, coalesce(item_id, 0), effective_from) where work_center_id is not null;

alter table qc_spc_signals
    alter column plan_id drop not null,
    alter column item_id drop not null,
    add column work_center_id int references work_centers(id) on delete cascade,
    drop constraint qc_spc_signals_doc,
    add constraint qc_spc_signals_doc check (num_nonnulls(inspection_id, check_id, sample_id, work_center_id) = 1),
    add constraint qc_spc_signals_source check ((work_center_id is null) = (plan_id is not null)),
    add constraint qc_spc_signals_item check (work_center_id is not null or item_id is not null),
    add constraint qc_spc_signals_wc_p check (work_center_id is null or (chart = 'p' and criterion = ''));
create unique index ux_qc_spc_signals_wc on qc_spc_signals (work_center_id, coalesce(item_id, 0), subgroup_date) where work_center_id is not null;
