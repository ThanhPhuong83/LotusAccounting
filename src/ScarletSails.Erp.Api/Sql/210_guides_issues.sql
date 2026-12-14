-- 210: Hướng dẫn theo màn hình + góp ý / báo lỗi.
--   screen_guides: hướng dẫn ngắn cho từng màn (khoá = mã màn hình trên web), dùng chung mọi đơn vị — quản trị hệ thống soạn; người dùng bấm "?" ở đầu màn để xem.
--     Chữ thuần (không HTML): dòng "# " = tiêu đề, "- " = gạch đầu dòng.
--   issues / issue_comments: người dùng gửi góp ý / báo lỗi / câu hỏi từ màn đang dùng (ghi kèm màn, mã lỗi nếu có); quản trị phân công, đổi trạng thái, trao đổi.
--     Người gửi xem / trao đổi phiếu của mình, tự đóng hoặc mở lại phiếu đã xử lý xong.
create table screen_guides (
    screen_key  varchar(100) primary key,
    body        text         not null,
    updated_by  int references users(id) on delete set null,
    updated_at  timestamptz  not null default now()
);

create table issues (
    id           serial primary key,
    company_id   int           not null references companies(id) on delete cascade,
    kind         varchar(10)   not null check (kind in ('bug', 'question', 'request')),
    title        varchar(200)  not null,
    body         text          not null,
    screen_key   varchar(100),
    screen_title varchar(200),
    error_ref    varchar(40),
    client_info  varchar(300),
    status       varchar(12)   not null default 'open' check (status in ('open', 'in_progress', 'resolved', 'closed')),
    priority     varchar(10)   not null default 'normal' check (priority in ('low', 'normal', 'high')),
    created_by   int references users(id) on delete set null,
    assigned_to  int references users(id) on delete set null,
    created_at   timestamptz   not null default now(),
    updated_at   timestamptz   not null default now(),
    resolved_at  timestamptz
);
create index ix_issues_company on issues (company_id, status, id desc);
create index ix_issues_creator on issues (created_by, id desc);

create table issue_comments (
    id        bigserial primary key,
    issue_id  int          not null references issues(id) on delete cascade,
    user_id   int references users(id) on delete set null,
    body      text         not null,
    at        timestamptz  not null default now()
);
create index ix_issue_comments_issue on issue_comments (issue_id, id);

create trigger trg_change_log after insert or update or delete on screen_guides
    for each row execute function erp_change_log('screen_key', '', '');
create trigger trg_change_log after insert or update or delete on issues
    for each row execute function erp_change_log('id', '', '');
