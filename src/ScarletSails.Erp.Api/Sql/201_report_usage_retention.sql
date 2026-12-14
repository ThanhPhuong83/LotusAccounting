-- 201: Trung tâm báo cáo — thời hạn giữ nhật ký xem / xuất báo cáo (report_usage), dùng chung mọi đơn vị. 0 = giữ mãi (mặc định, như trước).
-- Tác vụ nền "report-usage-purge" xoá dòng quá hạn.
create table if not exists report_center_options (
    id                  int          primary key check (id = 1),
    usage_keep_months   int          not null default 0 check (usage_keep_months between 0 and 120),
    updated_at          timestamptz,
    updated_by          int          references users(id) on delete set null
);
insert into report_center_options(id) values (1) on conflict do nothing;

create trigger trg_change_log after insert or update or delete on report_center_options
    for each row execute function erp_change_log('id', '', '');
