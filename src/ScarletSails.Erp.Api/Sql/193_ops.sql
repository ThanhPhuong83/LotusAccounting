-- 193: Vận hành hệ thống (C3): lịch sử sao lưu / khôi phục thử (do script máy chủ deploy/backup-db.sh, deploy/restore-drill.sh ghi),
-- lịch sử tiến trình nền (JobRunner), ngưỡng cảnh báo + email, trạng thái cảnh báo (không gửi lặp).

create table ops_backup_runs (
    id               bigserial primary key,
    kind             varchar(15) not null check (kind in ('backup', 'restore_drill')),
    started_at       timestamptz not null,
    finished_at      timestamptz not null default now(),
    status           varchar(10) not null check (status in ('ok', 'error')),
    host             varchar(200),
    db_name          varchar(200),
    file_path        varchar(1000),                -- bản dump (sao lưu) / bản dump được khôi phục thử
    size_bytes       bigint,
    tables_count     integer,
    rows_total       bigint,
    files_count      integer,                      -- tệp đính kèm trong thư mục (sao lưu) / tệp kiểm (khôi phục thử)
    files_bytes      bigint,
    files_bad        integer,                      -- khôi phục thử: tệp sai mã băm / thiếu
    tables_mismatch  integer,                      -- khôi phục thử: số bảng lệch số dòng
    duration_ms      bigint,
    backup_run_id    bigint references ops_backup_runs(id) on delete set null,  -- khôi phục thử: bản sao lưu đã dùng
    backup_age_hours numeric(10,1),                -- khôi phục thử: tuổi bản sao lưu lúc thử
    offsite_status   varchar(10) check (offsite_status in ('ok', 'error', 'skipped')),
    offsite_note     text,
    disk_free_pct    numeric(5,1),                 -- ổ chứa thư mục sao lưu, sau khi sao lưu
    message          text,
    details          jsonb                         -- sao lưu: {bảng: số dòng}; khôi phục thử: {bảng: [lúc sao lưu, sau khôi phục]} các bảng lệch
);
create index ix_ops_backup_runs on ops_backup_runs (kind, finished_at desc);

-- Trạng thái mới nhất của từng tác vụ nền (cập nhật mỗi lần chạy) và lịch sử chạy.
create table job_status (
    job                 varchar(60) primary key,
    last_started_at     timestamptz,
    last_finished_at    timestamptz,
    last_status         varchar(10),
    last_items          integer,
    last_message        text,
    last_error          text,
    last_ok_at          timestamptz,
    last_error_at       timestamptz,
    consecutive_errors  integer not null default 0,
    runs_total          bigint not null default 0,
    running             boolean not null default false
);

-- Tác vụ chạy dày (vd giao dịch nội bộ 15 giây) chỉ ghi lần có việc / lỗi / chạy tay; tác vụ thưa ghi mọi lần.
create table job_runs (
    id           bigserial primary key,
    job          varchar(60) not null,
    started_at   timestamptz not null,
    finished_at  timestamptz not null,
    duration_ms  bigint not null,
    status       varchar(10) not null check (status in ('ok', 'error')),
    items        integer not null default 0,
    message      text,
    error        text,
    trigger      varchar(10) not null check (trigger in ('schedule', 'manual')),
    user_id      integer
);
create index ix_job_runs on job_runs (job, started_at desc);
create index ix_job_runs_at on job_runs (started_at);

create table ops_settings (
    id                       integer primary key check (id = 1),
    backup_max_age_hours     integer not null default 26 check (backup_max_age_hours between 1 and 720),
    drill_max_age_days       integer not null default 90 check (drill_max_age_days between 1 and 3650),
    offsite_required         boolean not null default true,     -- cảnh báo khi bản sao lưu chưa được chép ra ngoài máy chủ
    error_spike_24h          integer not null default 20 check (error_spike_24h between 1 and 1000000),
    disk_min_free_pct        integer not null default 10 check (disk_min_free_pct between 1 and 90),
    job_error_streak         integer not null default 3 check (job_error_streak between 1 and 100),  -- lỗi liên tiếp → mức cao
    job_runs_keep_days       integer not null default 90 check (job_runs_keep_days between 1 and 3650),
    notify_enabled           boolean not null default true,
    notify_emails            text not null default '',          -- trống = người nhận của nhật ký lỗi (trống nữa = người dùng quản trị)
    notify_company_id        integer,                           -- trống = như nhật ký lỗi
    renotify_hours           integer not null default 24 check (renotify_hours between 1 and 720),
    updated_at               timestamptz,
    updated_by               integer
);
insert into ops_settings (id) values (1);

-- Cảnh báo đang mở: gửi email khi mới xuất hiện / nâng mức / quá renotify_hours; hết thì báo "đã ổn" một lần.
create table ops_alerts (
    key               varchar(100) primary key,
    level             varchar(10) not null check (level in ('warn', 'crit')),
    title             text not null,
    message           text not null,
    first_at          timestamptz not null default now(),
    last_seen_at      timestamptz not null default now(),
    notified_at       timestamptz,
    notified_level    varchar(10),
    resolved_at       timestamptz,
    resolved_notified boolean not null default false
);

create table ops_state (
    id                integer primary key check (id = 1),
    last_check_at     timestamptz,
    last_notify_at    timestamptz,
    last_notify_error text
);
insert into ops_state (id) values (1);

create trigger trg_change_log after insert or update or delete on ops_settings
    for each row execute function erp_change_log('id', '', '');
