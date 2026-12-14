-- 208: Webhook (gửi sự kiện ra hệ thống khác) + nhật ký tích hợp.
--   Sự kiện lấy từ nhật ký thay đổi (191 — ghi ở CSDL nên mọi đường sửa đều có): chứng từ (thêm / sửa / xoá / ghi sổ / bỏ ghi sổ), đơn hàng, đối tượng, vật tư hàng hoá.
--   Tác vụ nền đọc change_log từ con trỏ, lập lần gửi cho webhook đang bật khớp sự kiện + đơn vị, gửi HTTP POST JSON (ký HMAC-SHA256 nếu khai biến môi trường chứa khoá
--   — khoá không lưu CSDL), thử lại theo nấc thời gian, quá số lần → lỗi; gửi lại tay được.
--   api_call_log: lần gọi API bằng khoá (X-Api-Key) — đường dẫn, mã trả về, thời gian, IP; không ghi thân yêu cầu.
create table webhooks (
    id          serial primary key,
    company_id  int           not null references companies(id) on delete cascade,
    name        varchar(100)  not null,
    url         varchar(500)  not null,
    events      text[]        not null default '{}',
    secret_env  varchar(100),
    is_active   boolean       not null default true,
    created_by  int references users(id) on delete set null,
    created_at  timestamptz   not null default now(),
    updated_at  timestamptz   not null default now()
);
create index ix_webhooks_company on webhooks (company_id) where is_active;

create table webhook_deliveries (
    id               bigserial primary key,
    webhook_id       int           not null references webhooks(id) on delete cascade,
    company_id       int           not null references companies(id) on delete cascade,
    event            varchar(40)   not null,
    change_id        bigint,
    payload          jsonb         not null,
    status           varchar(10)   not null default 'pending' check (status in ('pending', 'sent', 'failed')),
    attempts         int           not null default 0,
    next_attempt_at  timestamptz   not null default now(),
    last_status_code int,
    last_error       text,
    response         varchar(500),
    duration_ms      int,
    created_at       timestamptz   not null default now(),
    sent_at          timestamptz
);
create index ix_webhook_deliveries_due on webhook_deliveries (next_attempt_at) where status = 'pending';
create index ix_webhook_deliveries_hook on webhook_deliveries (webhook_id, id desc);
create index ix_webhook_deliveries_company on webhook_deliveries (company_id, id desc);

create unique index ux_webhook_deliveries_change on webhook_deliveries (webhook_id, change_id) where change_id is not null;

-- Con trỏ đọc change_log theo mã giao dịch (tx_id): chỉ xử lý giao dịch đã kết thúc (tx_id < xmin của snapshot hiện tại) — giao dịch commit muộn
-- (mã nhỏ, id dòng nhỏ) không bị bỏ sót. Bắt đầu từ hiện tại (không gửi lại lịch sử cũ).
create table webhook_state (
    id       int primary key check (id = 1),
    last_tx  bigint not null
);
insert into webhook_state(id, last_tx) values (1, pg_snapshot_xmin(pg_current_snapshot())::text::bigint);
create index if not exists ix_change_log_tx on change_log (tx_id);

create table api_call_log (
    id           bigserial primary key,
    company_id   int references companies(id) on delete cascade,
    api_key_id   int references api_keys(id) on delete set null,
    key_prefix   varchar(12),
    method       varchar(10)  not null,
    path         varchar(300) not null,
    status_code  int          not null,
    duration_ms  int          not null,
    ip           varchar(60),
    at           timestamptz  not null default now()
);
create index ix_api_call_log_company on api_call_log (company_id, id desc);
create index ix_api_call_log_at on api_call_log (at);

create trigger trg_change_log after insert or update or delete on webhooks
    for each row execute function erp_change_log('id', '', '');
