-- =====================================================================
-- 263: Quản lý định mức — nhiều bộ định mức cho một sản phẩm, mỗi bộ nhiều bản theo ngày hiệu lực, có lý do đổi và duyệt.
--   * boms: bộ định mức (sản xuất / gia công ngoài / làm thử). bom_versions: các bản của bộ; bản đang dùng (active) có hiệu lực từ valid_from (null = từ đầu)
--     đến trước bản active kế tiếp. Không ghi đè: sửa bản đang dùng = bản mới cùng ngày bắt đầu, bản cũ thành replaced.
--   * bom_defaults: bộ mặc định của sản phẩm theo ngày; bom_id null = từ ngày đó ngừng dùng định mức. Giữ theo ngày để báo cáo, khấu trừ TTĐB các kỳ trước
--     không đổi khi chọn bộ khác.
--   * bom_norms: định mức mặc định có hiệu lực theo khoảng ngày, quy về 1 sản phẩm — mọi nơi cần định mức mặc định đọc view này.
--   * Thay cho item_boms, item_bom_history (030, 085): chuyển hết sang rồi bỏ.
-- =====================================================================

create table boms (
    id         serial primary key,
    company_id int          not null references companies(id) on delete cascade,
    product_id int          not null references items(id) on delete cascade,
    code       varchar(20)  not null,
    name       varchar(200) not null,
    kind       varchar(12)  not null default 'production' check (kind in ('production', 'subcontract', 'trial')),
    is_active  boolean      not null default true,
    note       varchar(500),
    created_by int,
    created_at timestamptz  not null default now(),
    unique (product_id, code)
);
create index ix_boms_company on boms(company_id, product_id);

create table bom_versions (
    id            serial primary key,
    company_id    int           not null references companies(id) on delete cascade,
    bom_id        int           not null references boms(id) on delete cascade,
    version_no    int           not null,
    valid_from    date,
    base_quantity numeric(18,3) not null default 1 check (base_quantity > 0),
    status        varchar(10)   not null check (status in ('draft', 'active', 'replaced')),
    reason        varchar(500),
    reject_note   varchar(500),
    created_by    int,
    created_at    timestamptz   not null default now(),
    approved_by   int,
    approved_at   timestamptz,
    unique (bom_id, version_no)
);
create index ix_bom_versions_company on bom_versions(company_id);
create unique index ux_bom_versions_active on bom_versions(bom_id, coalesce(valid_from, '-infinity'::date)) where status = 'active';
create unique index ux_bom_versions_draft on bom_versions(bom_id) where status = 'draft';

-- quantity: cho base_quantity sản phẩm.
create table bom_lines (
    id          serial primary key,
    company_id  int           not null references companies(id) on delete cascade,
    version_id  int           not null references bom_versions(id) on delete cascade,
    line_no     int           not null,
    material_id int           not null references items(id),
    quantity    numeric(18,6) not null check (quantity > 0),
    loss_rate   numeric(9,4)  not null default 0 check (loss_rate >= 0 and loss_rate < 100),
    note        text,
    unique (version_id, material_id)
);
create index ix_bom_lines_material on bom_lines(company_id, material_id);

create table bom_defaults (
    id         serial primary key,
    company_id int         not null references companies(id) on delete cascade,
    product_id int         not null references items(id) on delete cascade,
    kind       varchar(12) not null check (kind in ('production', 'subcontract')),
    bom_id     int         references boms(id) on delete cascade,
    valid_from date,
    created_by int,
    created_at timestamptz not null default now()
);
create unique index ux_bom_defaults on bom_defaults(product_id, kind, coalesce(valid_from, '-infinity'::date));
create index ix_bom_defaults_company on bom_defaults(company_id, product_id);

-- ---------------- chuyển dữ liệu
insert into boms(company_id, product_id, code, name)
select distinct company_id, product_id, '01', 'Định mức chính'
from (select company_id, product_id from item_boms union select company_id, product_id from item_bom_history) x;

insert into bom_versions(company_id, bom_id, version_no, valid_from, status, reason)
select b.company_id, b.id, row_number() over (partition by b.id order by p.valid_from nulls first), p.valid_from, 'active', 'Chuyển từ định mức đã có'
from boms b join (select product_id, valid_from from item_bom_history union select product_id, valid_from from item_boms) p on p.product_id = b.product_id;

insert into bom_lines(company_id, version_id, line_no, material_id, quantity, loss_rate, note)
select b.company_id, v.id, row_number() over (partition by v.id order by x.id), x.material_id, x.quantity, x.loss_rate, x.note
from boms b join bom_versions v on v.bom_id = b.id
join (select id, product_id, material_id, quantity, loss_rate, note, valid_from from item_bom_history
      union all select id, product_id, material_id, quantity, loss_rate, note, valid_from from item_boms) x
  on x.product_id = b.product_id and x.valid_from is not distinct from v.valid_from;

insert into bom_defaults(company_id, product_id, kind, bom_id) select company_id, product_id, 'production', id from boms;
-- Đã bỏ định mức (chỉ còn định mức cũ): ngừng từ sau ngày cuối của định mức cũ.
insert into bom_defaults(company_id, product_id, kind, bom_id, valid_from)
select h.company_id, h.product_id, 'production', null, max(h.valid_to) + 1
from item_bom_history h where not exists(select 1 from item_boms c where c.product_id = h.product_id) group by 1, 2;

drop table item_bom_history;
drop table item_boms;

-- ---------------- định mức mặc định theo khoảng ngày
create view bom_norms as
with d as (
    select company_id, product_id, kind, bom_id, valid_from,
           lead(valid_from) over (partition by company_id, product_id, kind order by valid_from nulls first) - 1 as valid_to
    from bom_defaults
), v as (
    select company_id, bom_id, id, version_no, base_quantity, valid_from,
           lead(valid_from) over (partition by company_id, bom_id order by valid_from nulls first) - 1 as valid_to
    from bom_versions where status = 'active'
)
select d.company_id, d.product_id, d.kind, d.bom_id, v.id as version_id, greatest(d.valid_from, v.valid_from) as valid_from, least(d.valid_to, v.valid_to) as valid_to,
       l.id as line_id, l.line_no, l.material_id, round(l.quantity / v.base_quantity, 10) as quantity, l.loss_rate, l.note
from d join v on v.company_id = d.company_id and v.bom_id = d.bom_id
join bom_lines l on l.version_id = v.id
where coalesce(greatest(d.valid_from, v.valid_from), '-infinity'::date) <= coalesce(least(d.valid_to, v.valid_to), 'infinity'::date);

-- ---------------- lệnh sản xuất giữ bản định mức đã dùng; SL cho 1 sản phẩm đủ số lẻ khi định mức khai cho nhiều sản phẩm
alter table production_order_lines add column bom_version_id int references bom_versions(id) on delete set null;
create index ix_production_order_lines_bom on production_order_lines(bom_version_id) where bom_version_id is not null;
alter table production_order_materials alter column per_unit type numeric(24,10);
alter table subcontract_order_materials alter column per_unit type numeric(24,10);

-- Định mức lưu xong phải duyệt mới dùng (mặc định không).
alter table company_settings add column bom_approval boolean not null default false;

-- ---------------- bản vẽ, quy cách của bộ định mức
alter table attachments add column bom_id int references boms(id) on delete cascade;
alter table attachments drop constraint attachments_one_owner;
alter table attachments add constraint attachments_one_owner
    check (num_nonnulls(voucher_id, order_id, asset_id, loan_id, partner_id, cash_request_id, job_id, qc_inspection_id, close_task_id, bom_id) = 1);
create index ix_attachments_bom on attachments(bom_id) where bom_id is not null;

create trigger trg_change_log after insert or update or delete on boms for each row execute function erp_change_log('id', '', '');
create trigger trg_change_log after insert or update or delete on bom_versions for each row execute function erp_change_log('id', 'bom_id', 'boms');
create trigger trg_change_log after insert or update or delete on bom_defaults for each row execute function erp_change_log('id', '', '');
