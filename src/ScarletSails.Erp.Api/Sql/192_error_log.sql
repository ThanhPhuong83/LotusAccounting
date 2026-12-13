-- 192: Nhật ký lỗi hệ thống (C2).
-- Ghi lỗi chưa xử lý của API (5xx, trả mã lỗi cho người dùng), lỗi tiến trình nền (mọi LogError có ngoại lệ) và lỗi JavaScript trên trình duyệt.
-- Lỗi trùng (cùng loại + ngoại lệ + thông điệp đã chuẩn hoá + vị trí + đường dẫn) gom vào một nhóm có số lần / lần đầu / lần cuối.
-- Lỗi nghiệp vụ 4xx (ErpException, trùng mã, đang dùng…) không ghi.

create table error_groups (
    id              bigserial primary key,
    fingerprint     varchar(64) not null unique,              -- sha256 hex của khoá gom
    kind            varchar(10) not null check (kind in ('api', 'job', 'web')),
    exception_type  varchar(200) not null,
    message         text not null,                             -- thông điệp lần gần nhất (đã cắt)
    location        varchar(300),                              -- tệp / hàm đầu tiên của phần mềm trong stack
    path            varchar(300),                              -- đường dẫn đã chuẩn hoá (số → {id}); tiến trình nền: tên tiến trình
    sql_state       varchar(10),
    first_at        timestamptz not null default now(),
    last_at         timestamptz not null default now(),
    count           bigint not null default 1,
    status          varchar(10) not null default 'new' check (status in ('new', 'reviewed', 'fixed', 'ignored')),
    resolution      text,
    status_at       timestamptz,
    status_by       integer,
    reopened_at     timestamptz,                               -- đã sửa mà lỗi lại → mở lại
    notify_pending  boolean not null default true,             -- chờ gửi email cho quản trị
    notified_at     timestamptz,
    ai_analysis     text,
    ai_model        varchar(100),
    ai_at           timestamptz,
    ai_by           integer
);
create index ix_error_groups_last on error_groups (last_at desc);
create index ix_error_groups_status on error_groups (status, last_at desc);
create index ix_error_groups_notify on error_groups (id) where notify_pending;

create table error_events (
    id              bigserial primary key,
    group_id        bigint not null references error_groups(id) on delete cascade,
    ref             varchar(12) not null unique,               -- mã lỗi báo cho người dùng
    at              timestamptz not null default now(),
    kind            varchar(10) not null,
    company_id      integer,                                   -- không FK: giữ dòng khi xoá đơn vị
    user_id         integer,
    method          varchar(10),
    path            varchar(500),                              -- đường dẫn thật (giá trị nhạy cảm trong query đã che)
    status_code     integer,
    source          varchar(200),                              -- tên logger (tiến trình nền) / tệp JS
    context         text,                                      -- câu ghi log của tiến trình nền / màn hình web
    exception_type  varchar(200) not null,
    message         text not null,
    detail          text,                                      -- ngoại lệ đầy đủ (gồm lỗi bên trong + stack), đã cắt
    ip              varchar(64),
    user_agent      varchar(400)
);
create index ix_error_events_group on error_events (group_id, at desc);
create index ix_error_events_at on error_events (at);

create table error_log_settings (
    id                      integer primary key check (id = 1),
    retention_days          integer not null default 180 check (retention_days between 0 and 3650),  -- 0 = giữ mãi
    notify_enabled          boolean not null default true,
    notify_emails           text not null default '',          -- trống = email của người dùng quản trị đang hoạt động
    notify_company_id       integer,                           -- cấu hình thư của đơn vị dùng để gửi; trống = đơn vị đầu tiên đã bật gửi thư
    notify_interval_minutes integer not null default 15 check (notify_interval_minutes between 1 and 1440),
    updated_at              timestamptz,
    updated_by              integer
);
insert into error_log_settings (id) values (1);

-- Trạng thái chạy (không ghi nhật ký thay đổi): lần gửi thư cuối, lỗi gửi cuối.
create table error_log_state (
    id                integer primary key check (id = 1),
    last_notify_at    timestamptz,
    last_notify_error text
);
insert into error_log_state (id) values (1);

-- Phân tích lỗi bằng AI ghi nhật ký sử dụng AI với tính năng 'errors'.
alter table ai_usage drop constraint ai_usage_feature_check;
alter table ai_usage add constraint ai_usage_feature_check check (feature in ('chat', 'insights', 'test', 'errors'));

-- Thay đổi cấu hình nhật ký lỗi cũng ghi nhật ký thay đổi (191).
create trigger trg_change_log after insert or update or delete on error_log_settings
    for each row execute function erp_change_log('id', '', '');
