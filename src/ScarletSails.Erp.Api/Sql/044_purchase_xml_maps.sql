-- Nhập hoá đơn mua từ XML: ghi nhớ dòng hàng của từng nhà cung cấp (theo MST + tên hàng đã chuẩn hoá) ứng với mặt hàng nào, lần sau tự ghép.
create table purchase_xml_maps (
    company_id      int          not null references companies(id) on delete cascade,
    seller_tax_code varchar(20)  not null,
    line_key        varchar(300) not null,
    item_id         int          not null references items(id) on delete cascade,
    updated_at      timestamptz  not null default now(),
    primary key (company_id, seller_tax_code, line_key)
);
