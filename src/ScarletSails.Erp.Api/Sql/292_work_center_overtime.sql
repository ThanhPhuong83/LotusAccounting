-- =====================================================================
-- 292_work_center_overtime: làm thêm giờ ngoài ca của trung tâm công việc.
--   work_center_overtime: một lần làm thêm — trung tâm, ngày (ngày bắt đầu), giờ bắt đầu / kết thúc (kết thúc <= bắt đầu: qua nửa đêm), số phút nghỉ.
--     Giờ làm thêm (đã trừ nghỉ) × số máy × hiệu suất cộng vào năng lực ngày của trung tâm (cả ngày nghỉ); khung làm thêm là một "ca" của ngày khi xếp giờ, ca,
--     tính OEE (thời gian có kế hoạch), ghi ca của lượt làm ở trạm. Không trùng ca hay khung làm thêm khác của trung tâm (kiểm ở API).
--   company_settings.overtime_year_limit: giới hạn giờ làm thêm một năm để cảnh báo — 200 giờ, hoặc 300 giờ với ngành, nghề, công việc được phép
--     (Điều 107 BLLĐ 2019, Điều 61 NĐ 145/2020/NĐ-CP). Giới hạn ngày (50% giờ bình thường; ngày nghỉ 12 giờ), tháng (40 giờ) theo luật, chỉ cảnh báo.
-- =====================================================================
alter table company_settings add column overtime_year_limit int not null default 200 check (overtime_year_limit in (200, 300));

create table work_center_overtime (
    id              serial       primary key,
    company_id      int          not null references companies(id) on delete cascade,
    work_center_id  int          not null references work_centers(id) on delete cascade,
    day             date         not null,
    start_time      time         not null,
    end_time        time         not null,
    break_minutes   int          not null default 0 check (break_minutes >= 0),
    note            varchar(300),
    created_by      int,
    created_at      timestamptz  not null default now(),
    check (start_time <> end_time)
);
create index ix_work_center_overtime_center on work_center_overtime (work_center_id, day);
create index ix_work_center_overtime_company on work_center_overtime (company_id, day);

create trigger trg_change_log after insert or update or delete on work_center_overtime for each row execute function erp_change_log('id', '', '');
