-- =====================================================================
-- 167_intra_group: giao dịch nội bộ giữa các đơn vị.
--   * Quan hệ từng cặp đơn vị: 'branch' = cấp trên (A) – đơn vị trực thuộc hạch toán phụ thuộc (B), dùng TK 136 / 336 (Thông tư 99/2025/TT-BTC);
--     'group' = hai công ty cùng tập đoàn (mẹ – con, các công ty con) — 131 / 331, 1388 / 3388, 128 / 341 (136 / 336 không dùng giữa các pháp nhân).
--     Mỗi bên chỉ định đối tượng trong sổ của mình đại diện cho đơn vị kia.
--   * Chứng từ ghi sổ có đối tượng nội bộ trên TK nội bộ → hàng đợi (trigger sổ cái) → tự lập phiếu kế toán nháp đối ứng ở đơn vị kia theo bảng ánh xạ
--     TK (TK nội bộ + TK đối ứng); liên kết nguồn – đích, trạng thái lệch / lỗi / huỷ.
--   * Biên bản đối chiếu theo cặp + ngày (hai bên xác nhận), phiếu bù trừ 136 / 336.
--   * Báo cáo tổng hợp / hợp nhất: khoá đơn vị (unit_key) và đơn vị mà đối tượng đại diện (partner_unit_key) theo quan hệ khai báo, mã số thuế dự phòng.
--   * TK cấp 2 của 136 / 336 theo TT 99/2025: thêm 1362, 1363, 3361, 3362, 3363, 3368 vào mẫu; đơn vị đang dùng thêm khi TK 336 chưa phát sinh.
-- =====================================================================

-- ---------- TK cấp 2 của 136 / 336 ----------
insert into account_templates (template, code, name, parent_code, nature, track_partner)
select 'VN', x.code, x.name, x.parent, x.nature, false
from (values ('1362', 'Phải thu nội bộ về chênh lệch tỷ giá', '136', 'D'),
             ('1363', 'Phải thu nội bộ về chi phí đi vay đủ điều kiện được vốn hoá', '136', 'D'),
             ('3361', 'Phải trả nội bộ về vốn kinh doanh', '336', 'C'),
             ('3362', 'Phải trả nội bộ về chênh lệch tỷ giá', '336', 'C'),
             ('3363', 'Phải trả nội bộ về chi phí đi vay đủ điều kiện được vốn hoá', '336', 'C'),
             ('3368', 'Phải trả nội bộ khác', '336', 'B')) as x(code, name, parent, nature)
where exists (select 1 from account_templates t where t.template = 'VN' and t.code = x.parent)
  and not exists (select 1 from account_templates t where t.template = 'VN' and t.code = x.code);

insert into accounts (company_id, code, name, parent_code, level, nature, track_partner)
select a.company_id, x.code, x.name, x.parent, a.level + 1, x.nature, false
from (values ('1362', 'Phải thu nội bộ về chênh lệch tỷ giá', '136', 'D'),
             ('1363', 'Phải thu nội bộ về chi phí đi vay đủ điều kiện được vốn hoá', '136', 'D')) as x(code, name, parent, nature)
join accounts a on a.code = x.parent
where exists (select 1 from accounts c where c.company_id = a.company_id and c.parent_code = '136')
  and not exists (select 1 from accounts c where c.company_id = a.company_id and c.code = x.code);

-- 336 đang là TK chi tiết: chỉ chia TK con khi chưa có số dư đầu kỳ / phát sinh trên đúng TK 336 (đơn vị đã dùng tự thêm TK con và chuyển số dư).
insert into accounts (company_id, code, name, parent_code, level, nature, track_partner)
select a.company_id, x.code, x.name, x.parent, a.level + 1, x.nature, false
from (values ('3361', 'Phải trả nội bộ về vốn kinh doanh', '336', 'C'),
             ('3362', 'Phải trả nội bộ về chênh lệch tỷ giá', '336', 'C'),
             ('3363', 'Phải trả nội bộ về chi phí đi vay đủ điều kiện được vốn hoá', '336', 'C'),
             ('3368', 'Phải trả nội bộ khác', '336', 'B')) as x(code, name, parent, nature)
join accounts a on a.code = x.parent
where not exists (select 1 from accounts c where c.company_id = a.company_id and c.code = x.code)
  and not exists (select 1 from ledger_entries l where l.company_id = a.company_id and l.account = '336')
  and not exists (select 1 from opening_balances o where o.company_id = a.company_id and o.account = '336')
  and not exists (select 1 from voucher_lines vl join vouchers v on v.id = vl.voucher_id
                  where v.company_id = a.company_id and (vl.debit_account = '336' or vl.credit_account = '336'));

-- ---------- Quan hệ nội bộ ----------
create table intra_relations (
    id              serial primary key,
    kind            varchar(10)  not null check (kind in ('branch', 'group')),
    company_a_id    int          not null references companies(id) on delete cascade,   -- branch: đơn vị cấp trên
    company_b_id    int          not null references companies(id) on delete cascade,   -- branch: đơn vị trực thuộc
    partner_a_id    int          not null references partners(id),                      -- đối tượng trong sổ A đại diện B
    partner_b_id    int          not null references partners(id),                      -- đối tượng trong sổ B đại diện A
    capital_account varchar(20),                                                        -- branch: TK đơn vị trực thuộc ghi vốn được cấp (3361 / 411x)
    from_date       date         not null,                                              -- chứng từ hạch toán từ ngày này mới tự lập đối ứng
    auto_draft      boolean      not null default true,
    is_active       boolean      not null default true,
    note            text,
    updated_by      int,
    updated_at      timestamptz  not null default now(),
    check (company_a_id <> company_b_id),
    check (kind = 'branch' or capital_account is null)
);
create unique index ux_intra_relations_pair on intra_relations (least(company_a_id, company_b_id), greatest(company_a_id, company_b_id));
create unique index ux_intra_relations_pa on intra_relations (partner_a_id);
create unique index ux_intra_relations_pb on intra_relations (partner_b_id);

-- TK nội bộ: chứng từ của bên from_side ghi TK đầu source_prefix với đối tượng nội bộ → bên kia ghi target_account ở chiều ngược lại.
create table intra_account_map (
    id            serial primary key,
    relation_id   int          not null references intra_relations(id) on delete cascade,
    from_side     char(1)      not null check (from_side in ('a', 'b')),
    source_prefix varchar(20)  not null,
    target_account varchar(20) not null,
    unique (relation_id, from_side, source_prefix)
);

-- TK đối ứng: TK đối ứng trên chứng từ nguồn (đầu source_prefix) → TK đối ứng trên phiếu bên kia. Không khớp: cùng số TK nếu bên kia có TK chi tiết đó.
create table intra_contra_map (
    id            serial primary key,
    relation_id   int          not null references intra_relations(id) on delete cascade,
    from_side     char(1)      not null check (from_side in ('a', 'b')),
    source_prefix varchar(20)  not null,
    -- Vế của TK nguồn trên chứng từ gốc: 'd' Nợ, 'c' Có, '*' cả hai (dòng có chiều được ưu tiên hơn '*' cùng độ dài đầu TK).
    source_dir    char(1)      not null default '*' check (source_dir in ('d', 'c', '*')),
    target_account varchar(20) not null,
    unique (relation_id, from_side, source_prefix, source_dir)
);

-- ---------- Hàng đợi: chứng từ có thay đổi sổ cái ở đơn vị có quan hệ nội bộ ----------
create table intra_queue (
    voucher_id  bigint       primary key,
    company_id  int          not null,
    queued_at   timestamptz  not null default now()
);

create function trg_ledger_intra_queue() returns trigger language plpgsql as $$
begin
    if tg_op = 'INSERT' then
        insert into intra_queue(voucher_id, company_id)
        select distinct n.voucher_id, n.company_id from new_rows n
        where exists (select 1 from intra_relations r where r.is_active and n.company_id in (r.company_a_id, r.company_b_id))
        on conflict (voucher_id) do nothing;
    else
        insert into intra_queue(voucher_id, company_id)
        select distinct o.voucher_id, o.company_id from old_rows o
        where exists (select 1 from intra_relations r where r.is_active and o.company_id in (r.company_a_id, r.company_b_id))
        on conflict (voucher_id) do nothing;
    end if;
    return null;
end $$;

create trigger ledger_intra_queue_ins after insert on ledger_entries
    referencing new table as new_rows for each statement execute function trg_ledger_intra_queue();
create trigger ledger_intra_queue_del after delete on ledger_entries
    referencing old table as old_rows for each statement execute function trg_ledger_intra_queue();

-- ---------- Liên kết chứng từ nguồn – chứng từ đối ứng ----------
-- state: ok = khớp; pending = chưa lập (tắt tự lập); error = chưa lập được (message); changed = nguồn đổi sau khi bên kia đã ghi sổ; source_deleted = nguồn đã huỷ / bỏ ghi sổ mà bên kia
-- đã ghi sổ; target_deleted = phiếu đối ứng bị xoá; ignored = bỏ qua có lý do. mode manual = ghép tay với chứng từ có sẵn ở bên kia.
create table intra_links (
    id                bigserial    primary key,
    relation_id       int          not null references intra_relations(id) on delete cascade,
    source_company_id int          not null references companies(id) on delete cascade,
    source_voucher_id bigint       not null,
    source_type       varchar(4)   not null,
    source_no         varchar(30)  not null,
    source_date       date         not null,
    target_company_id int          not null references companies(id) on delete cascade,
    target_voucher_id bigint       references vouchers(id) on delete set null,
    mode              varchar(10)  not null default 'auto' check (mode in ('auto', 'manual')),
    state             varchar(20)  not null check (state in ('ok', 'pending', 'error', 'changed', 'source_deleted', 'target_deleted', 'ignored')),
    message           text,
    signature         text,
    amount            numeric(18,2) not null default 0,
    reason            text,
    created_at        timestamptz  not null default now(),
    updated_at        timestamptz  not null default now(),
    updated_by        int,
    unique (source_voucher_id, relation_id)
);
create unique index ux_intra_links_target on intra_links (target_voucher_id) where target_voucher_id is not null;
create index ix_intra_links_rel on intra_links (relation_id, source_date);

-- ---------- Biên bản đối chiếu ----------
create table intra_recons (
    id              serial       primary key,
    relation_id     int          not null references intra_relations(id) on delete cascade,
    as_of           date         not null,
    a_balance       numeric(18,2) not null,          -- số dư (Nợ − Có) TK nội bộ trong sổ A với đối tượng đại diện B
    b_balance       numeric(18,2) not null,
    diff            numeric(18,2) not null,          -- a_balance + b_balance (khớp = 0)
    detail          jsonb        not null default '{}',
    a_confirmed_by  int,
    a_confirmed_at  timestamptz,
    a_note          text,
    b_confirmed_by  int,
    b_confirmed_at  timestamptz,
    b_note          text,
    created_by      int,
    created_at      timestamptz  not null default now(),
    unique (relation_id, as_of)
);

-- Phiếu bù trừ 136 / 336 lập từ biên bản: không tự lập đối ứng (mỗi bên tự bù trừ trong sổ của mình).
create table intra_offsets (
    voucher_id  bigint  primary key references vouchers(id) on delete cascade,
    recon_id    int     not null references intra_recons(id) on delete cascade,
    company_id  int     not null references companies(id) on delete cascade
);

-- ---------- Khoá đơn vị cho báo cáo tổng hợp / hợp nhất ----------
-- Mã số thuế của đơn vị; trống hoặc trùng mã số thuế đơn vị khác (đơn vị trực thuộc dùng chung MST) → '#' + id.
create function unit_key(p_company int) returns varchar language sql stable as $$
    select case when nullif(trim(c.tax_code), '') is null
                  or exists (select 1 from companies o where o.id <> c.id and nullif(trim(o.tax_code), '') = nullif(trim(c.tax_code), ''))
                then '#' || c.id else trim(c.tax_code) end
    from companies c where c.id = p_company
$$;

-- Đơn vị mà đối tượng đại diện: theo quan hệ nội bộ đang dùng; không có → mã số thuế đối tượng.
create function partner_unit_key(p_partner int) returns varchar language sql stable as $$
    select coalesce(
        (select unit_key(case when r.partner_a_id = p_partner then r.company_b_id else r.company_a_id end)
         from intra_relations r where r.is_active and p_partner in (r.partner_a_id, r.partner_b_id) limit 1),
        (select nullif(trim(p.tax_code), '') from partners p where p.id = p_partner))
$$;
