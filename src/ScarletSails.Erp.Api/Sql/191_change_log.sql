-- 191: Nhật ký thay đổi theo trường (đợt Hệ thống — C1). Trigger CSDL ghi giá trị cũ → mới của từng trường cho danh mục, cấu hình và chứng từ
-- (người dùng chọn 13/12) — mọi đường sửa (màn hình, nhập Excel, API, tác vụ nền) đều được ghi. Người sửa / đơn vị / yêu cầu lấy từ biến phiên
-- erp.user_id / erp.company_id / erp.source do ứng dụng đặt mỗi lần mở kết nối (trống = hệ thống / tác vụ nền / cập nhật CSDL).
-- Dòng chứng từ hiện được xoá rồi ghi lại khi sửa: ghi từng dòng (I / D) kèm chứng từ cha + tx_id; màn hình gộp thành "sửa dòng / thêm / xoá" và bỏ dòng không đổi.
create table if not exists change_log (
    id            bigserial    primary key,
    at            timestamptz  not null default now(),
    tx_id         bigint       not null default txid_current(),
    company_id    int,
    user_id       int,                                   -- không khoá ngoại: giữ nhật ký khi xoá người dùng
    source        varchar(200),                          -- vd "PUT /api/partners/12"
    table_name    varchar(60)  not null,
    row_id        varchar(160) not null,
    parent_table  varchar(60),
    parent_id     varchar(60),
    op            char(1)      not null check (op in ('I', 'U', 'D')),
    changes       jsonb        not null                  -- {cột: [cũ, mới]}; thêm: cũ = null; xoá: mới = null
);
create index if not exists ix_change_log_row on change_log (table_name, row_id, id);
create index if not exists ix_change_log_parent on change_log (parent_table, parent_id, id) where parent_table is not null;
create index if not exists ix_change_log_at on change_log (at);
create index if not exists ix_change_log_company on change_log (company_id, id);
create index if not exists ix_change_log_user on change_log (user_id, id);

-- Số năm giữ nhật ký thay đổi (0 = giữ mãi — mặc định). Tiến trình nền xoá bản ghi quá hạn.
create table if not exists change_log_settings (
    id               int          primary key check (id = 1),
    retention_years  int          not null default 0 check (retention_years between 0 and 100),
    updated_at       timestamptz,
    updated_by       int          references users(id) on delete set null
);
insert into change_log_settings(id) values (1) on conflict do nothing;

-- Giá trị dài (ghi chú, JSON lớn) cắt còn 1000 ký tự.
create or replace function erp_cl_trunc(v jsonb) returns jsonb language sql immutable as $$
    select case
        when v is null or v = 'null'::jsonb then null
        when jsonb_typeof(v) = 'string' and length(v #>> '{}') > 1000 then to_jsonb(left(v #>> '{}', 1000) || '…')
        when jsonb_typeof(v) in ('object', 'array') and length(v::text) > 1000 then to_jsonb(left(v::text, 1000) || '…')
        else v end
$$;

-- TG_ARGV: [0] cột khoá (phẩy), [1] cột trỏ bản ghi cha (hoặc ''), [2] bảng cha (hoặc '').
create or replace function erp_change_log() returns trigger language plpgsql as $$
declare
    keycols  text[] := string_to_array(TG_ARGV[0], ',');
    pcol     text := nullif(TG_ARGV[1], '');
    ptab     text := nullif(TG_ARGV[2], '');
    o        jsonb;
    n        jsonb;
    r        jsonb;
    diff     jsonb := '{}'::jsonb;
    k        text;
    rid      text;
    cid      int;
    -- Cột hệ thống tự cập nhật / bí mật: không ghi.
    skip     text[] := array['created_at', 'created_by', 'updated_at', 'updated_by', 'posted_at', 'posted_by', 'last_login_at', 'failed_count',
                             'locked_at', 'locked_until', 'password_policy_ok', 'password_changed_at', 'last_sync_at', 'last_used_at'];
begin
    if TG_OP <> 'INSERT' then o := to_jsonb(OLD); end if;
    if TG_OP <> 'DELETE' then n := to_jsonb(NEW); end if;
    r := coalesce(n, o);
    for k in select jsonb_object_keys(r) loop
        continue when k = any(skip) or k like '%\_enc' or k like '%\_hash' or k like '%secret%';
        if TG_OP = 'UPDATE' then
            if (o -> k) is distinct from (n -> k) then
                diff := diff || jsonb_build_object(k, jsonb_build_array(erp_cl_trunc(o -> k), erp_cl_trunc(n -> k)));
            end if;
        elsif (r -> k) is not null and (r -> k) <> 'null'::jsonb then
            diff := diff || jsonb_build_object(k, case when TG_OP = 'INSERT' then jsonb_build_array(null, erp_cl_trunc(n -> k))
                                                      else jsonb_build_array(erp_cl_trunc(o -> k), null) end);
        end if;
    end loop;
    if TG_OP = 'UPDATE' and diff = '{}'::jsonb then return null; end if;
    select string_agg(r ->> c, ',') into rid from unnest(keycols) c;
    cid := coalesce(nullif(r ->> 'company_id', '')::int, nullif(current_setting('erp.company_id', true), '')::int);
    insert into change_log(company_id, user_id, source, table_name, row_id, parent_table, parent_id, op, changes)
    values (cid, nullif(current_setting('erp.user_id', true), '')::int, nullif(current_setting('erp.source', true), ''),
            TG_TABLE_NAME, coalesce(rid, '?'), ptab, case when pcol is not null then r ->> pcol end, left(TG_OP, 1), diff);
    return null;
end $$;

-- Gắn trigger: (bảng, cột khoá, cột cha, bảng cha). Bảng chưa có (CSDL cũ) thì bỏ qua.
do $$
declare
    t record;
begin
    for t in select * from (values
        -- Danh mục
        ('accounts', 'id', '', ''), ('partners', 'id', '', ''), ('partner_groups', 'id', '', ''), ('bank_accounts', 'id', '', ''),
        ('jobs', 'id', '', ''), ('contracts', 'id', '', ''), ('payroll_mappings', 'id', '', ''), ('loan_contracts', 'id', '', ''),
        ('hr_cost_mappings', 'id', '', ''), ('items', 'id', '', ''), ('item_groups', 'id', '', ''), ('item_units', 'id', 'item_id', 'items'),
        ('warehouses', 'id', '', ''), ('warehouse_bins', 'id', '', ''), ('fixed_assets', 'id', '', ''), ('cash_recurring', 'id', '', ''),
        ('promotions', 'id', '', ''), ('consolidation_links', 'id', '', ''), ('expense_items', 'id', '', ''), ('stat_codes', 'id', '', ''),
        ('risky_taxpayers', 'id', '', ''), ('standard_costs', 'id', '', ''), ('wip_openings', 'id', '', ''), ('commission_rules', 'id', '', ''),
        ('mrp_forecasts', 'id', '', ''), ('price_lists', 'id', '', ''), ('price_list_items', 'id', 'price_list_id', 'price_lists'),
        ('costing_elements', 'id', '', ''), ('approval_rules', 'id', '', ''), ('sod_rules', 'id', '', ''), ('voucher_templates', 'id', '', ''),
        ('exchange_rates', 'id', '', ''), ('currencies', 'code', '', ''), ('opening_balances', 'id', '', ''), ('item_openings', 'id', '', ''),
        ('work_centers', 'id', '', ''), ('routing_operations', 'id', '', ''), ('item_boms', 'id', '', ''), ('budgets', 'id', '', ''),
        ('budget_lines', 'id', 'budget_id', 'budgets'), ('close_task_templates', 'id', '', ''),
        -- Cấu hình
        ('companies', 'id', '', ''), ('company_settings', 'company_id', '', ''), ('users', 'id', '', ''), ('roles', 'id', '', ''),
        ('user_companies', 'user_id,company_id', 'user_id', 'users'), ('user_data_scopes', 'id', '', ''), ('fiscal_periods', 'company_id,year,month', '', ''),
        ('login_policy', 'id', '', ''), ('ldap_settings', 'id', '', ''), ('sso_providers', 'id', '', ''), ('mail_settings', 'company_id', '', ''),
        ('mail_templates', 'company_id,kind,min_days', '', ''), ('einvoice_settings', 'company_id', '', ''), ('einvoice_connections', 'id', '', ''),
        ('einvoice_series', 'id', '', ''), ('budget_control_settings', 'company_id', '', ''), ('credit_settings', 'company_id', '', ''),
        ('rpt_settings', 'company_id', '', ''), ('ai_settings', 'id', '', ''), ('ai_providers', 'id', '', ''), ('ai_privacy', 'id', '', ''),
        ('ai_assistant_settings', 'id', '', ''), ('support_settings', 'id', '', ''), ('api_keys', 'id', '', ''), ('cycle_count_policies', 'company_id', '', ''),
        ('purchase_xml_maps', 'company_id,seller_tax_code,line_key', '', ''), ('rpt_account_map', 'id', '', ''), ('change_log_settings', 'id', '', ''),
        -- Chứng từ
        ('vouchers', 'id', '', ''), ('voucher_lines', 'id', 'voucher_id', 'vouchers'), ('trade_lines', 'id', 'voucher_id', 'vouchers'),
        ('orders', 'id', '', ''), ('order_lines', 'id', 'order_id', 'orders')
    ) as v(tbl, keys, pcol, ptab)
    loop
        if to_regclass('public.' || t.tbl) is null then continue; end if;
        execute format('drop trigger if exists trg_change_log on %I', t.tbl);
        execute format('create trigger trg_change_log after insert or update or delete on %I for each row execute function erp_change_log(%L, %L, %L)',
                       t.tbl, t.keys, t.pcol, t.ptab);
    end loop;
end $$;
