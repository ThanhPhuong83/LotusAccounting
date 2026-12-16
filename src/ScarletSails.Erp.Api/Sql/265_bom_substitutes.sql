-- =====================================================================
-- 265: Vật tư thay thế, hao hụt cố định mỗi lệnh (kỹ thuật sản phẩm đợt 2).
--   * bom_lines.fixed_loss: lượng hao cố định của mỗi lệnh sản xuất (chỉnh máy, cắt thử), cộng thêm vào hao hụt %. Không chia theo base_quantity.
--   * bom_substitutes: vật tư được phép thay cho dòng định mức; 1 đơn vị vật tư chính = factor đơn vị vật tư thay; ưu tiên số nhỏ trước; thời gian cho phép.
--   * Lệnh sản xuất chụp lại cả hai lúc lập lệnh, như định mức.
-- =====================================================================

alter table bom_lines add column fixed_loss numeric(18,6) not null default 0 check (fixed_loss >= 0);

create table bom_substitutes (
    id          serial primary key,
    company_id  int           not null references companies(id) on delete cascade,
    line_id     int           not null references bom_lines(id) on delete cascade,
    material_id int           not null references items(id),
    factor      numeric(18,6) not null default 1 check (factor > 0),
    priority    int           not null default 1 check (priority between 1 and 99),
    valid_from  date,
    valid_to    date,
    note        varchar(300),
    check (valid_to is null or valid_from is null or valid_to >= valid_from),
    unique (line_id, material_id)
);
create index ix_bom_substitutes_material on bom_substitutes(company_id, material_id);

alter table production_order_materials add column fixed_qty numeric(18,6) not null default 0;

create table production_order_substitutes (
    id            serial primary key,
    material_row  int           not null references production_order_materials(id) on delete cascade,
    substitute_id int           not null references items(id),
    factor        numeric(18,6) not null,
    priority      int           not null,
    valid_from    date,
    valid_to      date
);
create index ix_production_order_substitutes_row on production_order_substitutes(material_row);

create or replace view bom_norms as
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
       l.id as line_id, l.line_no, l.material_id, round(l.quantity / v.base_quantity, 10) as quantity, l.loss_rate, l.note, l.fixed_loss
from d join v on v.company_id = d.company_id and v.bom_id = d.bom_id
join bom_lines l on l.version_id = v.id
where coalesce(greatest(d.valid_from, v.valid_from), '-infinity'::date) <= coalesce(least(d.valid_to, v.valid_to), 'infinity'::date);
