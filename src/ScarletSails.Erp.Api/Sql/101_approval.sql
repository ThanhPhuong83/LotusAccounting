-- =====================================================================
-- 101_approval: bộ phê duyệt nhiều cấp dùng chung.
--   approval_rules / approval_steps: quy trình duyệt theo đối tượng (chứng từ theo loại / đề nghị thu, chi) và số tiền từ ngưỡng;
--     mỗi cấp duyệt là một người dùng hoặc một vai trò. Nhiều quy trình cùng khớp → lấy quy trình có ngưỡng cao nhất.
--   approval_requests (+ bước chụp lại lúc gửi, nhật ký thao tác): một lần gửi duyệt; duyệt lần lượt từng cấp.
--   Chứng từ khớp quy trình chỉ được ở trạng thái "đã ghi sổ" khi có lần duyệt xong với số tiền >= tổng tiền chứng từ
--   (trigger kiểm lúc commit — áp cho mọi đường ghi sổ: form, ghi sổ hàng loạt, nhập Excel, mua bán…; phiên tính lại giá xuất /
--   tỷ giá ghi sổ không bị chặn).
-- =====================================================================

create table approval_rules (
    id            serial primary key,
    company_id    int           not null references companies(id) on delete cascade,
    name          varchar(150)  not null,
    doc_kind      varchar(20)   not null check (doc_kind in ('voucher', 'cash_request')),
    -- chứng từ: mã loại chứng từ (PC, BN, PK, MH…); đề nghị thu / chi: receipt / payment
    doc_types     text[]        not null default '{}',
    min_amount    numeric(18,2) not null default 0 check (min_amount >= 0),
    is_active     boolean       not null default true,
    note          text,
    created_at    timestamptz   not null default now()
);
create index ix_approval_rules_company on approval_rules (company_id, doc_kind) where is_active;

create table approval_steps (
    rule_id   int          not null references approval_rules(id) on delete cascade,
    level     int          not null check (level between 1 and 9),
    name      varchar(100) not null,
    user_id   int references users(id) on delete restrict,
    role_id   int references roles(id) on delete restrict,
    primary key (rule_id, level),
    check ((user_id is null) <> (role_id is null))
);

create table approval_requests (
    id               bigserial primary key,
    company_id       int           not null references companies(id) on delete cascade,
    voucher_id       bigint references vouchers(id) on delete cascade,
    cash_request_id  int references cash_requests(id) on delete cascade,
    doc_type         varchar(10)   not null,
    doc_no           varchar(40),
    amount           numeric(18,2) not null,
    rule_id          int references approval_rules(id) on delete set null,
    rule_name        varchar(150)  not null,
    levels           int           not null,
    current_level    int           not null default 1,
    status           varchar(12)   not null check (status in ('pending', 'approved', 'rejected', 'recalled')),
    submitted_by     int references users(id),
    submitted_at     timestamptz   not null default now(),
    submit_note      text,
    decided_at       timestamptz,
    check ((voucher_id is null) <> (cash_request_id is null))
);
create index ix_approval_requests_company on approval_requests (company_id, status);
create index ix_approval_requests_voucher on approval_requests (voucher_id) where voucher_id is not null;
create index ix_approval_requests_cash on approval_requests (cash_request_id) where cash_request_id is not null;
create unique index ux_approval_pending_voucher on approval_requests (voucher_id) where status = 'pending' and voucher_id is not null;
create unique index ux_approval_pending_cash on approval_requests (cash_request_id) where status = 'pending' and cash_request_id is not null;

-- Các cấp chụp lại lúc gửi: sửa quy trình sau đó không đổi lần gửi đang chờ.
create table approval_request_steps (
    request_id  bigint       not null references approval_requests(id) on delete cascade,
    level       int          not null,
    name        varchar(100) not null,
    user_id     int references users(id),
    role_id     int references roles(id),
    primary key (request_id, level)
);

create table approval_actions (
    id          bigserial primary key,
    request_id  bigint       not null references approval_requests(id) on delete cascade,
    level       int,
    user_id     int references users(id),
    action      varchar(12)  not null check (action in ('submit', 'approve', 'reject', 'recall')),
    note        text,
    at          timestamptz  not null default now()
);
create index ix_approval_actions_request on approval_actions (request_id);

-- Quy trình áp cho một chứng từ / đề nghị: khớp loại + số tiền, có ít nhất một cấp; ngưỡng cao nhất thắng.
create function approval_rule_for(p_company int, p_kind text, p_type text, p_amount numeric) returns int
language sql stable as $$
    select r.id from approval_rules r
    where r.company_id = p_company and r.is_active and r.doc_kind = p_kind and p_type = any(r.doc_types) and p_amount >= r.min_amount
      and exists (select 1 from approval_steps s where s.rule_id = r.id)
    order by r.min_amount desc, r.id
    limit 1
$$;

create function vouchers_approval_check() returns trigger
language plpgsql as $$
declare
    v record;
    rid int;
begin
    if coalesce(current_setting('erp.cost_recalc', true), '') = 'on' or coalesce(current_setting('erp.fx_recalc', true), '') = 'on' then
        return null;
    end if;
    -- Kiểm trạng thái cuối cùng của dòng lúc commit (giữa giao dịch có thể ghi sổ rồi trả về nháp).
    select id, company_id, voucher_type, voucher_no, status, total_amount_vnd into v from vouchers where id = new.id;
    if not found or v.status <> 'posted' then
        return null;
    end if;
    rid := approval_rule_for(v.company_id, 'voucher', v.voucher_type, v.total_amount_vnd);
    if rid is null then
        return null;
    end if;
    if exists (select 1 from approval_requests a where a.voucher_id = v.id and a.status = 'approved' and a.amount >= v.total_amount_vnd) then
        return null;
    end if;
    -- Phiếu thu / chi lập từ đề nghị thu / chi đã duyệt: không duyệt lại.
    if exists (select 1 from cash_requests c where c.voucher_id = v.id and c.amount >= v.total_amount_vnd) then
        return null;
    end if;
    raise exception using errcode = 'ER001',
        message = format('Chứng từ %s cần được duyệt theo quy trình "%s" trước khi ghi sổ — lưu nháp rồi bấm Gửi duyệt.',
                         v.voucher_no, (select name from approval_rules where id = rid));
end
$$;

create constraint trigger trg_vouchers_approval_ins after insert on vouchers
    deferrable initially deferred for each row when (new.status = 'posted')
    execute function vouchers_approval_check();
create constraint trigger trg_vouchers_approval_upd after update of status, total_amount_vnd on vouchers
    deferrable initially deferred for each row
    when (new.status = 'posted' and (old.status <> 'posted' or new.total_amount_vnd > old.total_amount_vnd))
    execute function vouchers_approval_check();
