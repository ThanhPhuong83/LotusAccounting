-- =====================================================================
-- 277_machine_data: điều hành xưởng, đợt 3 — lấy số liệu thẳng từ máy.
--   * machine_gateways: chương trình thu số liệu đặt tại xưởng (một máy tính nhỏ cạnh chuyền); xác thực bằng mã (chỉ lưu bản băm).
--   * machine_links: máy của trạm nối với bộ thu nào, giao thức (Modbus TCP, MQTT), địa chỉ bộ đếm và tín hiệu chạy, số sản phẩm mỗi lần đếm,
--     tự ghi dừng máy khi dừng quá bao nhiêu giây; trạng thái lần nhận cuối, lỗi bộ thu báo.
--   * machine_minutes: số đếm và số giây chạy của từng phút (bộ thu gửi lại thì thay số, không cộng dồn).
--   * machine_states: lúc máy chuyển chạy / dừng (căn cứ tự ghi dừng máy).
--   * shopfloor_downtimes.source: lần dừng do trạm bấm hay do máy báo. shopfloor_runs.machine_qty: số máy đếm được trong lượt làm (đối chiếu số công nhân báo).
-- =====================================================================

create table machine_gateways (
    id           serial       primary key,
    company_id   int          not null references companies(id) on delete cascade,
    code         varchar(30)  not null,
    name         varchar(150) not null,
    token_hash   varchar(64)  not null unique,
    token_hint   varchar(8)   not null,
    is_active    boolean      not null default true,
    last_seen    timestamptz,
    last_ip      varchar(60),
    version      varchar(30),
    buffered     int,
    created_by   int          not null,
    created_at   timestamptz  not null default now(),
    unique (company_id, code)
);

create table machine_links (
    station_id       int           primary key references shopfloor_stations(id) on delete cascade,
    company_id       int           not null references companies(id) on delete cascade,
    gateway_id       int           not null references machine_gateways(id),
    protocol         varchar(10)   not null check (protocol in ('modbus', 'mqtt')),
    config           jsonb         not null,
    units_per_count  numeric(12,4) not null default 1 check (units_per_count > 0),
    auto_downtime    boolean       not null default true,
    min_stop_seconds int           not null default 120 check (min_stop_seconds between 0 and 86400),
    is_active        boolean       not null default true,
    stop_since       timestamptz,
    last_data_at     timestamptz,
    last_state       varchar(5)    check (last_state in ('run', 'stop')),
    last_state_at    timestamptz,
    last_error       varchar(500),
    last_error_at    timestamptz,
    updated_by       int,
    updated_at       timestamptz   not null default now()
);

create table machine_minutes (
    station_id  int           not null references shopfloor_stations(id) on delete cascade,
    minute      timestamptz   not null check (extract(second from minute) = 0),
    counts      numeric(14,3) not null default 0 check (counts >= 0),
    run_seconds int           not null default 0 check (run_seconds between 0 and 60),
    received_at timestamptz   not null default now(),
    primary key (station_id, minute)
);

create table machine_states (
    id         bigserial   primary key,
    station_id int         not null references shopfloor_stations(id) on delete cascade,
    at         timestamptz not null,
    state      varchar(5)  not null check (state in ('run', 'stop')),
    unique (station_id, at, state)
);
create index ix_machine_states_station on machine_states(station_id, at);

alter table shopfloor_downtimes add column source varchar(10) not null default 'station' check (source in ('station', 'machine'));
alter table shopfloor_runs add column machine_qty numeric(14,3);

create trigger trg_change_log after insert or update or delete on machine_gateways for each row execute function erp_change_log('id', '', '');
