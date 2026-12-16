-- 246: hoá đơn mua đọc từ tệp có dòng chưa có mã hàng vẫn lưu được vào danh sách chờ; đủ mã mới lập hoá đơn mua và ghi sổ.
-- lines: cách ghép / lô / hạn dùng / serial / vị trí người dùng đã ghi cho từng dòng; mã hàng không ghi ở đây thì dò lại danh mục mỗi lần mở
-- (thêm, sửa mặt hàng hoặc sửa bảng ghép mã là hoá đơn chờ cập nhật theo).
create table purchase_xml_parked (
    id              bigserial primary key,
    company_id      int          not null references companies(id) on delete cascade,
    xml             text         not null,
    seller_tax_code varchar(20)  not null default '',
    seller_name     varchar(400) not null default '',
    invoice_series  varchar(20)  not null default '',
    invoice_no      varchar(30)  not null default '',
    invoice_date    date,
    warehouse_id    int          references warehouses(id) on delete set null,
    header_account  varchar(20)  not null default '331',
    lines           jsonb        not null default '[]'::jsonb,
    created_by      int          references users(id) on delete set null,
    created_at      timestamptz  not null default now(),
    updated_at      timestamptz  not null default now()
);
create unique index ux_purchase_xml_parked_invoice on purchase_xml_parked (company_id, seller_tax_code, upper(invoice_series), ltrim(invoice_no, '0')) where invoice_no <> '';

-- Tệp giữ tạm của hoá đơn chờ: không tự xoá sau 1 ngày, xoá cùng hoá đơn chờ hoặc chuyển thành tệp đính kèm khi lập hoá đơn mua.
alter table attachment_staging add column parked_id bigint references purchase_xml_parked(id) on delete cascade;
create index ix_attachment_staging_parked on attachment_staging (parked_id) where parked_id is not null;

-- Tên hàng nguyên văn trên hoá đơn (line_key là tên đã bỏ dấu) để hiện ở bảng ghép mã.
alter table purchase_xml_maps add column line_name varchar(300);
