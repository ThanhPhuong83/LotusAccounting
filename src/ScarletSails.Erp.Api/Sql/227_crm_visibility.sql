-- 227: CRM — quyền xem theo người phụ trách / nhóm bán hàng.
--   Quyền mới crm.all: xem / sửa mọi dữ liệu CRM của đơn vị. Không có crm.all: chỉ cơ hội / khách tiềm năng / hoạt động do mình phụ trách và của thành viên
--   các nhóm mình làm trưởng nhóm (bản ghi chưa có người phụ trách: người tạo). Người liên hệ, phân hạng khách: theo danh mục khách hàng (không giới hạn).
--   Giữ nguyên hành vi hiện tại: vai trò đang có crm.view được cấp thêm crm.all (quản trị bỏ bớt cho nhân viên bán hàng khi muốn giới hạn).
--   crm_teams / crm_team_members: nhóm bán hàng theo đơn vị (trưởng nhóm + thành viên; một người có thể ở nhiều nhóm).
create table if not exists crm_teams (
    id          serial        primary key,
    company_id  int           not null references companies(id) on delete cascade,
    name        varchar(100)  not null,
    manager_id  int           not null references users(id) on delete cascade,
    is_active   boolean       not null default true,
    created_at  timestamptz   not null default now(),
    unique (company_id, name)
);
create table if not exists crm_team_members (
    team_id  int  not null references crm_teams(id) on delete cascade,
    user_id  int  not null references users(id) on delete cascade,
    primary key (team_id, user_id)
);
create index if not exists ix_crm_team_members_user on crm_team_members(user_id);

update roles set permissions = array_append(permissions, 'crm.all') where 'crm.view' = any(permissions) and not ('crm.all' = any(permissions));

create trigger trg_change_log after insert or update or delete on crm_teams
    for each row execute function erp_change_log('id', '', '');
create trigger trg_change_log after insert or update or delete on crm_team_members
    for each row execute function erp_change_log('team_id,user_id', 'team_id', 'crm_teams');
