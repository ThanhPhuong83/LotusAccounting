-- Chống quét dữ liệu (236): giới hạn tốc độ gọi theo tài khoản / IP, phát hiện đọc bất thường, chặn bot AI theo User-Agent,
-- hạn mức xuất dữ liệu mỗi ngày + đóng dấu người xuất. Một dòng cấu hình dùng chung toàn hệ thống (như login_policy).
create table if not exists scrape_guard_settings (
    id                   int          primary key default 1 check (id = 1),
    enabled              boolean      not null default true,
    user_per_minute      int          not null default 1200 check (user_per_minute between 0 and 100000),
    ip_per_minute        int          not null default 3000 check (ip_per_minute between 0 and 100000),
    window_minutes       int          not null default 10 check (window_minutes between 1 and 60),
    read_limit           int          not null default 3000 check (read_limit between 0 and 1000000),
    detail_limit         int          not null default 600 check (detail_limit between 0 and 1000000),
    end_session          boolean      not null default false,
    notify               boolean      not null default true,
    block_bots           boolean      not null default true,
    bot_agents           text[]       not null default '{GPTBot,ChatGPT-User,OAI-SearchBot,ClaudeBot,Claude-Web,Claude-User,Claude-SearchBot,anthropic-ai,CCBot,PerplexityBot,Perplexity-User,Google-Extended,Bytespider,Amazonbot,Applebot-Extended,meta-externalagent,FacebookBot,cohere-ai,Diffbot,ImagesiftBot,omgili,Timpibot,YouBot,DuckAssistBot,MistralAI-User}',
    exempt_ranges        jsonb        not null default '[]'::jsonb,
    export_rows_per_day  int          not null default 0 check (export_rows_per_day between 0 and 100000000),
    export_stamp         boolean      not null default true,
    updated_at           timestamptz,
    updated_by           int          references users(id) on delete set null
);
insert into scrape_guard_settings (id) values (1) on conflict (id) do nothing;

comment on table scrape_guard_settings is 'Chống quét dữ liệu: giới hạn tốc độ, phát hiện đọc bất thường, chặn bot AI, hạn mức xuất (236)';
comment on column scrape_guard_settings.user_per_minute is 'Số lượt gọi API tối đa mỗi phút của một tài khoản (0 = không giới hạn)';
comment on column scrape_guard_settings.ip_per_minute is 'Số lượt gọi API tối đa mỗi phút từ một địa chỉ IP, kể cả chưa đăng nhập (0 = không giới hạn)';
comment on column scrape_guard_settings.window_minutes is 'Cửa sổ phát hiện đọc bất thường (phút)';
comment on column scrape_guard_settings.read_limit is 'Số lượt đọc dữ liệu (GET) của một tài khoản trong cửa sổ — vượt thì coi là bất thường (0 = tắt)';
comment on column scrape_guard_settings.detail_limit is 'Số lượt mở từng bản ghi theo mã số (GET …/{id}) trong cửa sổ — vượt thì coi là dò quét (0 = tắt)';
comment on column scrape_guard_settings.end_session is 'Phát hiện bất thường thì kết thúc phiên đăng nhập (lý do scrape)';
comment on column scrape_guard_settings.exempt_ranges is 'Dải IP miễn giới hạn tốc độ / phát hiện (máy chủ tích hợp nội bộ)';
comment on column scrape_guard_settings.export_rows_per_day is 'Số dòng xuất Excel / PDF / CSV tối đa mỗi tài khoản mỗi ngày (giờ Việt Nam; 0 = không giới hạn)';
comment on column scrape_guard_settings.export_stamp is 'Ghi tên người xuất và thời điểm ở chân trang tệp Excel / PDF';

create table if not exists scrape_events (
    id           bigserial    primary key,
    at           timestamptz  not null default now(),
    kind         varchar(20)  not null check (kind in ('rate_user', 'rate_ip', 'read_volume', 'detail_scan', 'bot', 'export_quota')),
    action       varchar(20)  not null check (action in ('throttle', 'alert', 'end_session', 'block', 'reject')),
    user_id      int          references users(id) on delete set null,
    company_id   int          references companies(id) on delete set null,
    ip           varchar(64),
    user_agent   varchar(300),
    path         varchar(300),
    count        int          not null default 0,
    limit_value  int          not null default 0,
    detail       varchar(500),
    notified_at  timestamptz
);
create index if not exists ix_scrape_events_at on scrape_events (at desc);
create index if not exists ix_scrape_events_notify on scrape_events (id) where notified_at is null;
comment on table scrape_events is 'Nhật ký chống quét dữ liệu: vượt tốc độ, đọc bất thường, bot bị chặn, vượt hạn mức xuất (236)';

create table if not exists export_usage (
    user_id   int     not null references users(id) on delete cascade,
    day       date    not null,
    rows      bigint  not null default 0,
    files     int     not null default 0,
    primary key (user_id, day)
);
comment on table export_usage is 'Số dòng / tệp mỗi tài khoản đã xuất trong ngày (giờ Việt Nam) — hạn mức xuất (236)';

alter table login_sessions drop constraint if exists login_sessions_revoked_reason_check;
alter table login_sessions add constraint login_sessions_revoked_reason_check
    check (revoked_reason in ('admin', 'new-login', 'disabled', 'password-change', 'password-reset', 'idle', 'self', 'ip', 'scrape'));
