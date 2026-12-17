-- =====================================================================
-- 274_shopfloor: điều hành xưởng, đợt 1 (tuỳ chọn, mặc định tắt).
--   * company_settings.shopfloor: bật tính năng.
--   * shopfloor_workers: công nhân (mã nhân viên trùng HRM), PIN băm, khoá tạm khi nhập sai nhiều lần.
--   * shopfloor_stations: trạm (máy tính bảng) gắn trung tâm công việc / máy, hoặc màn hình tổng xưởng (board). Mã trạm chỉ lưu bản băm.
--   * shopfloor_logins: công nhân có mặt ở trạm (đăng nhập, đăng xuất) — căn cứ chia giờ công.
--   * shopfloor_runs, shopfloor_run_events: một lượt làm công đoạn (bắt đầu, tạm dừng, tiếp tục, kết thúc); kết thúc thì lập báo cáo công đoạn.
--   * shopfloor_downtimes, downtime_reasons: dừng máy có lý do, có kế hoạch hay không.
--   * shopfloor_andon: gọi hỗ trợ tại chuyền và thời gian phản hồi.
--   * shopfloor_shifts, shopfloor_shift_centers: ca làm việc của trung tâm (thời gian có kế hoạch cho OEE).
--   * production_report_workers: giờ của từng công nhân trong một báo cáo công đoạn (đợt 2 gửi HRM).
--   Mã client_id (do trạm sinh) không trùng: trạm gửi lại khi mất mạng thì máy chủ không ghi hai lần.
-- =====================================================================

alter table company_settings add column shopfloor boolean not null default false;

create table shopfloor_workers (
    id            serial primary key,
    company_id    int          not null references companies(id) on delete cascade,
    code          varchar(50)  not null,
    name          varchar(150) not null,
    team          varchar(100),
    pin_hash      varchar(200),
    failed_count  int          not null default 0,
    locked_until  timestamptz,
    is_active     boolean      not null default true,
    unique (company_id, code)
);

create table shopfloor_stations (
    id             serial primary key,
    company_id     int          not null references companies(id) on delete cascade,
    code           varchar(30)  not null,
    name           varchar(150) not null,
    kind           varchar(8)   not null default 'station' check (kind in ('station', 'board')),
    work_center_id int          references work_centers(id),
    asset_id       int          references fixed_assets(id),
    token_hash     varchar(64)  not null unique,
    token_hint     varchar(8)   not null,
    is_active      boolean      not null default true,
    last_seen      timestamptz,
    created_by     int          not null,
    unique (company_id, code),
    check (kind = 'board' or work_center_id is not null)
);

create table shopfloor_logins (
    id         bigserial primary key,
    station_id int          not null references shopfloor_stations(id) on delete cascade,
    worker_id  int          not null references shopfloor_workers(id) on delete cascade,
    login_at   timestamptz  not null,
    logout_at  timestamptz,
    check (logout_at is null or logout_at >= login_at)
);
create index ix_shopfloor_logins_station on shopfloor_logins (station_id, login_at);
create unique index ux_shopfloor_logins_open on shopfloor_logins (worker_id) where logout_at is null;

create table shopfloor_runs (
    id           serial primary key,
    company_id   int          not null references companies(id) on delete cascade,
    run_key      uuid         not null unique,
    station_id   int          not null references shopfloor_stations(id),
    operation_id int          not null references production_order_operations(id) on delete cascade,
    started_at   timestamptz  not null,
    ended_at     timestamptz,
    status       varchar(8)   not null default 'running' check (status in ('running', 'paused', 'done')),
    report_id    int          references production_operation_reports(id) on delete set null,
    good_qty     numeric(18,3),
    total_qty    numeric(18,3),
    std_hours    numeric(14,5),
    check ((status = 'done') = (ended_at is not null))
);
create index ix_shopfloor_runs_station on shopfloor_runs (station_id, started_at);
create unique index ux_shopfloor_runs_active on shopfloor_runs (station_id) where status <> 'done';

create table shopfloor_run_events (
    id        bigserial primary key,
    run_id    int          not null references shopfloor_runs(id) on delete cascade,
    kind      varchar(6)   not null check (kind in ('pause', 'resume')),
    at        timestamptz  not null,
    client_id uuid         not null unique
);
create index ix_shopfloor_run_events_run on shopfloor_run_events (run_id, at);

create table downtime_reasons (
    id          serial primary key,
    company_id  int          not null references companies(id) on delete cascade,
    code        varchar(30)  not null,
    name        varchar(200) not null,
    planned     boolean      not null default false,
    maintenance boolean      not null default false,
    is_active   boolean      not null default true,
    unique (company_id, code)
);

create table shopfloor_downtimes (
    id           serial primary key,
    company_id   int          not null references companies(id) on delete cascade,
    down_key     uuid         not null unique,
    station_id   int          not null references shopfloor_stations(id),
    reason_id    int          references downtime_reasons(id),
    started_at   timestamptz  not null,
    ended_at     timestamptz,
    worker_id    int          references shopfloor_workers(id),
    note         varchar(500),
    check (ended_at is null or ended_at >= started_at)
);
create index ix_shopfloor_downtimes_station on shopfloor_downtimes (station_id, started_at);
create unique index ux_shopfloor_downtimes_open on shopfloor_downtimes (station_id) where ended_at is null;

create table shopfloor_andon (
    id          serial primary key,
    company_id  int          not null references companies(id) on delete cascade,
    client_id   uuid         not null unique,
    station_id  int          not null references shopfloor_stations(id),
    kind        varchar(12)  not null check (kind in ('material', 'quality', 'maintenance', 'leader')),
    note        varchar(300),
    worker_id   int          references shopfloor_workers(id),
    called_at   timestamptz  not null,
    accepted_at timestamptz,
    accepted_by int,
    done_at     timestamptz,
    done_by     int,
    downtime_id int          references shopfloor_downtimes(id) on delete set null
);
create index ix_shopfloor_andon_open on shopfloor_andon (company_id) where done_at is null;

create table shopfloor_shifts (
    id            serial primary key,
    company_id    int          not null references companies(id) on delete cascade,
    code          varchar(20)  not null,
    name          varchar(100) not null,
    start_time    time         not null,
    end_time      time         not null,
    break_minutes int          not null default 0 check (break_minutes >= 0),
    unique (company_id, code)
);

create table shopfloor_shift_centers (
    shift_id       int not null references shopfloor_shifts(id) on delete cascade,
    work_center_id int not null references work_centers(id) on delete cascade,
    primary key (shift_id, work_center_id)
);

create table production_report_workers (
    report_id int           not null references production_operation_reports(id) on delete cascade,
    worker_id int           not null references shopfloor_workers(id),
    hours     numeric(12,3) not null check (hours >= 0),
    primary key (report_id, worker_id)
);

create trigger trg_change_log after insert or update or delete on shopfloor_workers for each row execute function erp_change_log('id', '', '');
create trigger trg_change_log after insert or update or delete on shopfloor_stations for each row execute function erp_change_log('id', '', '');
