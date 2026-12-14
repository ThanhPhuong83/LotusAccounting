-- 213: Điều khiển tác vụ nền trên màn hình (Vận hành hệ thống).
--   job_overrides: tạm dừng chạy theo lịch (bắt buộc ghi lý do) / chu kỳ riêng thay chu kỳ cấu hình máy chủ. Không có dòng = theo cấu hình máy chủ.
--   Tác vụ tắt trong cấu hình máy chủ (appsettings) vẫn tắt — màn hình không bật được. Đổi ghi nhật ký kiểm toán + nhật ký thay đổi.
create table job_overrides (
    job              varchar(60)  primary key,
    paused           boolean      not null default false,
    interval_seconds int check (interval_seconds between 5 and 604800),
    note             varchar(300),
    updated_at       timestamptz  not null default now(),
    updated_by       int references users(id) on delete set null,
    check (not paused or coalesce(trim(note), '') <> '')
);

create trigger trg_change_log after insert or update or delete on job_overrides
    for each row execute function erp_change_log('job', '', '');
