-- Hoá đơn bán hàng (HD) / mua hàng (MH) định kỳ trên cùng mẫu chứng từ định kỳ: dòng hàng (mặt hàng, kho, số lượng, đơn giá, chiết khấu, thuế suất,
-- TK doanh thu / hàng – chi phí, vụ việc); đầu phiếu dùng đối tượng, TK công nợ (header_account), loại tiền / tỷ giá của mẫu.
alter table voucher_templates drop constraint voucher_templates_voucher_type_check;
alter table voucher_templates add constraint voucher_templates_voucher_type_check check (voucher_type in ('PT', 'PC', 'BC', 'BN', 'PK', 'HD', 'MH'));

create table voucher_template_items (
    id            serial primary key,
    template_id   int           not null references voucher_templates(id) on delete cascade,
    line_no       int           not null,
    item_id       int           not null references items(id),
    warehouse_id  int references warehouses(id),
    description   text,
    quantity      numeric(18,3) not null check (quantity > 0),
    unit_price    numeric(18,2) not null default 0 check (unit_price >= 0),
    discount_rate numeric(5,2),
    vat_rate      numeric(5,2),
    account       varchar(20),
    job_id        int references jobs(id)
);
create index voucher_template_items_tpl_idx on voucher_template_items(template_id);
