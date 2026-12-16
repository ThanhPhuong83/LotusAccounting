-- 248: AI chạy bằng tài khoản AI của chính người dùng trên máy của họ, qua lệnh claude / codex đã đăng nhập sẵn. Phần mềm không nhận, không lưu đăng nhập AI:
-- chương trình trên máy (scarlet-ai-runner.ps1) hỏi việc bằng mã kết nối, chạy lệnh, trả kết quả. Máy chỉ nhận việc do chính người đã ghép máy tạo ra.

-- Đơn vị cho phép hay không (mặc định không: số liệu người hỏi được xem sẽ tới nhà cung cấp AI của tài khoản cá nhân).
create table ai_cli_policies (
    company_id int         primary key references companies(id) on delete cascade,
    allowed    boolean     not null default false,
    updated_by int,
    updated_at timestamptz not null default now()
);

create table ai_cli_users (
    user_id    int         primary key references users(id) on delete cascade,
    enabled    boolean     not null default false,
    engine     varchar(10) not null default 'claude' check (engine in ('claude', 'codex')),
    model      varchar(40) not null default '',     -- trống = mặc định theo loại
    updated_at timestamptz not null default now()
);

-- Máy đã ghép: chỉ lưu SHA-256 của mã kết nối.
create table ai_cli_runners (
    id         uuid         primary key,
    user_id    int          not null references users(id) on delete cascade,
    token_hash char(64)     not null unique,
    label      varchar(100) not null default '',
    machine    varchar(100),
    version    varchar(20),
    engines    varchar(200),                        -- "claude 2.1.179;codex 0.178.0"
    created_at timestamptz  not null default now(),
    last_seen  timestamptz,
    revoked_at timestamptz
);
create index ix_ai_cli_runners_user on ai_cli_runners (user_id) where revoked_at is null;

-- Việc đang chờ / đang chạy. Chứa số liệu người hỏi được xem nên xoá ngay khi đọc xong kết quả; việc bỏ dở bị dọn sau 15 phút.
create table ai_cli_jobs (
    id          uuid        primary key,
    user_id     int         not null references users(id) on delete cascade,
    company_id  int         references companies(id) on delete cascade,
    runner_id   uuid        references ai_cli_runners(id) on delete cascade,
    status      varchar(10) not null default 'queued' check (status in ('queued', 'running', 'done', 'failed')),
    engine      varchar(10) not null,
    model       varchar(40) not null default '',
    effort      varchar(10) not null default '',
    system      text        not null default '',
    prompt      text        not null,
    images      bytea[]     not null default '{}',
    exit_code   int,
    stdout      text,
    stderr      text,
    created_at  timestamptz not null default now(),
    started_at  timestamptz,
    finished_at timestamptz
);
create index ix_ai_cli_jobs_queue on ai_cli_jobs (user_id, created_at) where status = 'queued';
