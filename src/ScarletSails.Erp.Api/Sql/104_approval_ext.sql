-- =====================================================================
-- 104_approval_ext: mở rộng phê duyệt nhiều cấp (101).
--   - Một cấp có nhiều người duyệt ("một trong các người"): user_ids — cùng với user_id (một người, dữ liệu cũ) và / hoặc role_id (vai trò);
--     ai khớp một trong các điều kiện đều duyệt được, một người duyệt là xong cấp.
--   - Uỷ quyền khi vắng: approval_delegations — trong khoảng ngày, người được uỷ quyền duyệt thay cho người uỷ quyền (các cấp người đó được duyệt,
--     kể cả qua vai trò của người đó); nhật ký ghi "thay cho".
--   - Tự ghi sổ khi duyệt xong: approval_rules.auto_post (chụp vào lần gửi): duyệt cấp cuối → chứng từ nháp ghi sổ luôn.
--   - Hàm approval_actor_for(request, level, user, ngày): null = không được duyệt; 0 = duyệt trực tiếp; > 0 = duyệt thay cho người dùng id đó.
-- =====================================================================

alter table approval_steps add column user_ids int[] not null default '{}';
alter table approval_steps drop constraint approval_steps_check;
alter table approval_steps add constraint approval_steps_approver_check check (user_id is not null or role_id is not null or cardinality(user_ids) > 0);

alter table approval_request_steps add column user_ids int[] not null default '{}';

alter table approval_rules add column auto_post boolean not null default false;
alter table approval_requests add column auto_post boolean not null default false;

alter table approval_actions add column on_behalf_of int references users(id);

create table approval_delegations (
    id           serial primary key,
    company_id   int          not null references companies(id) on delete cascade,
    user_id      int          not null references users(id) on delete cascade,   -- người uỷ quyền (vắng)
    delegate_id  int          not null references users(id) on delete cascade,   -- người được uỷ quyền
    from_date    date         not null,
    to_date      date         not null,
    note         text,
    created_by   int references users(id),
    created_at   timestamptz  not null default now(),
    check (user_id <> delegate_id),
    check (to_date >= from_date)
);
create index ix_approval_delegations on approval_delegations (company_id, delegate_id, from_date, to_date);

-- Người duyệt khớp một cấp: đúng người, nằm trong danh sách, hoặc có vai trò của cấp.
create or replace function approval_step_matches(s approval_request_steps, uid int) returns boolean
language sql stable as $$
    select s.user_id = uid or uid = any(s.user_ids)
        or (s.role_id is not null and s.role_id = (select role_id from users where id = uid))
$$;

create or replace function approval_actor_for(p_request bigint, p_level int, p_user int, p_day date) returns int
language sql stable as $$
    select case
        when approval_step_matches(s, p_user) then 0
        else (select d.user_id from approval_delegations d
              where d.company_id = a.company_id and d.delegate_id = p_user and p_day between d.from_date and d.to_date
                and d.user_id is distinct from a.submitted_by and approval_step_matches(s, d.user_id)
              order by d.id limit 1)
    end
    from approval_requests a join approval_request_steps s on s.request_id = a.id and s.level = p_level
    where a.id = p_request
$$;

-- Tên người duyệt của một cấp để hiển thị: các người dùng (một hoặc nhiều) + vai trò.
create or replace function approval_approver_names(p_user int, p_users int[], p_role int) returns text
language sql stable as $$
    select nullif(concat_ws(', ',
        (select string_agg(u.full_name, ', ' order by u.full_name) from users u where u.id = p_user or u.id = any(p_users)),
        (select r.name from roles r where r.id = p_role)), '')
$$;
