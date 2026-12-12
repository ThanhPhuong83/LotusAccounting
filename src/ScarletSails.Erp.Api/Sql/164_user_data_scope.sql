-- =====================================================================
-- 164_user_data_scope: phạm vi dữ liệu theo người dùng + quy tắc xung đột quyền (phân tách nhiệm vụ).
--   * user_data_scopes: người dùng (không phải quản trị) chỉ làm việc với kho / mã thống kê (bộ phận, kênh, khu vực — gồm cả mã con) / vụ việc
--     (dự án) được giao trong từng đơn vị. Chiều không có dòng nào = không giới hạn chiều đó; không có dòng nào cả = không giới hạn.
--     Người bị giới hạn: chỉ dùng các chức năng đã hỗ trợ phạm vi (chứng từ, chứng từ hàng hoá, đơn hàng, đề nghị thu / chi, tồn kho, danh mục);
--     chức năng khác (sổ cái, báo cáo tài chính, thuế, giá thành, báo cáo tổng hợp toàn đơn vị…) bị chặn.
--   * Chứng từ trong phạm vi (cùng một quy tắc khi xem và khi ghi):
--       - kho: mọi kho / kho nhận trên dòng hàng phải thuộc phạm vi; chiều này chỉ áp khi chứng từ có kho;
--       - mã thống kê / vụ việc: mọi dòng (dòng hàng với chứng từ hàng hoá, dòng hạch toán với chứng từ khác — bỏ dòng chênh lệch tỷ giá ghi sổ tự sinh;
--         vụ việc bên Có khi tách vụ việc hai bên) phải gắn mã / vụ việc thuộc phạm vi;
--       - phải có ít nhất một chiều giới hạn áp được lên chứng từ (chứng từ không mang chiều nào của người dùng thì không thấy, không sửa).
--     Đơn hàng: mã thống kê theo dòng; vụ việc của đơn (gán khi tính giá theo đơn) nếu có phải thuộc phạm vi. Đề nghị thu / chi: thêm mã thống kê, vụ việc.
--   * sod_rules: cặp quyền xung đột theo đơn vị (nạp bộ mặc định lần đầu, đơn vị thêm / sửa / tắt / xoá); sod_acceptances: chấp nhận rủi ro cho từng
--     người dùng × quy tắc (lý do, biện pháp kiểm soát bù đắp, hạn, người chấp nhận; thu hồi được).
-- =====================================================================

create table if not exists user_data_scopes (
    id           serial primary key,
    company_id   int          not null references companies(id) on delete cascade,
    user_id      int          not null references users(id) on delete cascade,
    warehouse_id int          references warehouses(id) on delete cascade,
    stat_code_id int          references stat_codes(id) on delete cascade,
    job_id       int          references jobs(id) on delete cascade,
    created_by   int          references users(id) on delete set null,
    created_at   timestamptz  not null default now(),
    constraint user_data_scopes_one_dim check (num_nonnulls(warehouse_id, stat_code_id, job_id) = 1)
);
create unique index if not exists ux_user_data_scopes on user_data_scopes (company_id, user_id, coalesce(warehouse_id, 0), coalesce(stat_code_id, 0), coalesce(job_id, 0));
create index if not exists ix_user_data_scopes_user on user_data_scopes (user_id, company_id);

alter table cash_requests add column if not exists stat_code_id int references stat_codes(id);
alter table cash_requests add column if not exists job_id int references jobs(id);

alter table companies add column if not exists sod_seeded boolean not null default false;

create table if not exists sod_rules (
    id          serial primary key,
    company_id  int           not null references companies(id) on delete cascade,
    code        varchar(20)   not null,
    name        varchar(200)  not null,
    perm_a      varchar(40)   not null,
    perm_b      varchar(40)   not null,
    risk        text,
    is_active   boolean       not null default true,
    is_default  boolean       not null default false,
    updated_by  int           references users(id) on delete set null,
    updated_at  timestamptz   not null default now(),
    constraint sod_rules_pair check (perm_a <> perm_b),
    unique (company_id, code)
);

create table if not exists sod_acceptances (
    id          serial primary key,
    company_id  int           not null references companies(id) on delete cascade,
    rule_id     int           not null references sod_rules(id) on delete cascade,
    user_id     int           not null references users(id) on delete cascade,
    reason      text          not null,
    mitigation  text          not null,
    expires_on  date,
    accepted_by int           not null references users(id),
    accepted_at timestamptz   not null default now(),
    revoked_by  int           references users(id),
    revoked_at  timestamptz,
    revoke_note text
);
create unique index if not exists ux_sod_acceptances_active on sod_acceptances (rule_id, user_id) where revoked_at is null;

-- Mã của từng chiều trong phạm vi người dùng (mã thống kê gồm cả mã con, mọi cấp). null = không giới hạn chiều đó.
create or replace function user_scope_ids(p_company int, p_user int, p_dim text) returns int[]
language sql stable as $$
    with recursive base as (
        select case p_dim when 'warehouse' then s.warehouse_id when 'job' then s.job_id else s.stat_code_id end as id
        from user_data_scopes s
        where s.company_id = p_company and s.user_id = p_user
          and case p_dim when 'warehouse' then s.warehouse_id when 'job' then s.job_id else s.stat_code_id end is not null
    ), tree as (
        select id from base
        union
        select c.id from stat_codes c join tree t on c.parent_id = t.id where p_dim = 'stat_code'
    )
    select array_agg(distinct id order by id) from tree
$$;

-- Chứng từ (chứng từ kế toán / hàng hoá) thuộc phạm vi dữ liệu của người dùng.
create or replace function voucher_in_user_scope(p_voucher bigint, p_user int) returns boolean
language plpgsql stable as $$
declare
    c int; wh int[]; jb int[]; sc int[]; trade boolean; applied int := 0;
begin
    select company_id into c from vouchers where id = p_voucher;
    if c is null then return false; end if;
    wh := user_scope_ids(c, p_user, 'warehouse');
    jb := user_scope_ids(c, p_user, 'job');
    sc := user_scope_ids(c, p_user, 'stat_code');
    if wh is null and jb is null and sc is null then return true; end if;
    trade := exists(select 1 from trade_lines t where t.voucher_id = p_voucher);

    if wh is not null and trade and exists(select 1 from trade_lines t where t.voucher_id = p_voucher
                                             and (t.warehouse_id is not null or t.to_warehouse_id is not null)) then
        if exists(select 1 from trade_lines t where t.voucher_id = p_voucher
                    and ((t.warehouse_id is not null and t.warehouse_id <> all(wh))
                      or (t.to_warehouse_id is not null and t.to_warehouse_id <> all(wh)))) then
            return false;
        end if;
        applied := applied + 1;
    end if;

    if jb is not null then
        if trade then
            if exists(select 1 from trade_lines t where t.voucher_id = p_voucher and (t.job_id is null or t.job_id <> all(jb))) then return false; end if;
        else
            if not exists(select 1 from voucher_lines l where l.voucher_id = p_voucher and not l.fx_adjust)
               or exists(select 1 from voucher_lines l where l.voucher_id = p_voucher and not l.fx_adjust
                           and (l.job_id is null or l.job_id <> all(jb)
                                or (l.credit_job_split and l.credit_job_id is not null and l.credit_job_id <> all(jb)))) then
                return false;
            end if;
        end if;
        applied := applied + 1;
    end if;

    if sc is not null then
        if trade then
            if exists(select 1 from trade_lines t where t.voucher_id = p_voucher and (t.stat_code_id is null or t.stat_code_id <> all(sc))) then return false; end if;
        else
            if not exists(select 1 from voucher_lines l where l.voucher_id = p_voucher and not l.fx_adjust)
               or exists(select 1 from voucher_lines l where l.voucher_id = p_voucher and not l.fx_adjust
                           and (l.stat_code_id is null or l.stat_code_id <> all(sc))) then
                return false;
            end if;
        end if;
        applied := applied + 1;
    end if;
    return applied > 0;
end $$;

-- Đơn hàng thuộc phạm vi: mã thống kê mọi dòng; vụ việc của đơn (nếu có).
create or replace function order_in_user_scope(p_order int, p_user int) returns boolean
language plpgsql stable as $$
declare
    c int; j int; wh int[]; jb int[]; sc int[]; applied int := 0;
begin
    select company_id, job_id into c, j from orders where id = p_order;
    if c is null then return false; end if;
    wh := user_scope_ids(c, p_user, 'warehouse');
    jb := user_scope_ids(c, p_user, 'job');
    sc := user_scope_ids(c, p_user, 'stat_code');
    if wh is null and jb is null and sc is null then return true; end if;
    if jb is not null and j is not null then
        if j <> all(jb) then return false; end if;
        applied := applied + 1;
    end if;
    if sc is not null then
        if not exists(select 1 from order_lines l where l.order_id = p_order)
           or exists(select 1 from order_lines l where l.order_id = p_order and (l.stat_code_id is null or l.stat_code_id <> all(sc))) then
            return false;
        end if;
        applied := applied + 1;
    end if;
    return applied > 0;
end $$;

-- Đề nghị thu / chi thuộc phạm vi: mã thống kê, vụ việc của đề nghị.
create or replace function cash_request_in_user_scope(p_request int, p_user int) returns boolean
language plpgsql stable as $$
declare
    c int; j int; s int; wh int[]; jb int[]; sc int[]; applied int := 0;
begin
    select company_id, job_id, stat_code_id into c, j, s from cash_requests where id = p_request;
    if c is null then return false; end if;
    wh := user_scope_ids(c, p_user, 'warehouse');
    jb := user_scope_ids(c, p_user, 'job');
    sc := user_scope_ids(c, p_user, 'stat_code');
    if wh is null and jb is null and sc is null then return true; end if;
    if jb is not null then
        if j is null or j <> all(jb) then return false; end if;
        applied := applied + 1;
    end if;
    if sc is not null then
        if s is null or s <> all(sc) then return false; end if;
        applied := applied + 1;
    end if;
    return applied > 0;
end $$;
