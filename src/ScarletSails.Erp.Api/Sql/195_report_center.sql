-- 195: Trung tâm báo cáo — cấu hình từng báo cáo theo đơn vị (bật / được xuất / tên hiển thị / vai trò), yêu thích, nhật ký xem / xuất.
-- Mã báo cáo = khoá màn hình ở web (danh mục ở Domain/ReportCatalog). Không có dòng = mặc định: bật, được xuất, mọi vai trò có quyền cơ sở
-- (báo cáo bảo mật về lương: chỉ quản trị cho tới khi cấp vai trò).

create table report_settings (
    company_id   int          not null references companies(id) on delete cascade,
    report_code  varchar(80)  not null,
    enabled      boolean      not null default true,
    can_export   boolean      not null default true,
    display_name varchar(150),
    role_ids     int[],                      -- null = mọi vai trò có quyền cơ sở; mảng = chỉ các vai trò này
    updated_at   timestamptz  not null default now(),
    updated_by   int references users(id) on delete set null,
    primary key (company_id, report_code)
);

create trigger trg_change_log after insert or update or delete on report_settings
    for each row execute function erp_change_log('company_id,report_code', '', '');

create table report_favorites (
    user_id     int          not null references users(id) on delete cascade,
    company_id  int          not null references companies(id) on delete cascade,
    report_code varchar(80)  not null,
    created_at  timestamptz  not null default now(),
    primary key (user_id, company_id, report_code)
);

create table report_usage (
    id          bigserial primary key,
    company_id  int          not null references companies(id) on delete cascade,
    user_id     int          references users(id) on delete set null,
    report_code varchar(80)  not null,
    action      varchar(10)  not null check (action in ('view', 'export')),
    detail      varchar(300),
    at          timestamptz  not null default now()
);
create index ix_report_usage_user on report_usage (user_id, company_id, at desc);
create index ix_report_usage_code on report_usage (company_id, report_code, at desc);
create index ix_report_usage_at on report_usage (at);
