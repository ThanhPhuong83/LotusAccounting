-- 251: hoá đơn mua, phiếu nhập kho nhập từ Excel có mã hàng chưa khai lưu vào danh sách chờ; đủ mã mới lập chứng từ và ghi sổ.
-- rows: các dòng đã đọc từ tệp (giữ nguyên mã trong tệp). codes: mã trong tệp (viết hoa) → mặt hàng kế toán đã chọn; mã không có ở đây thì dò danh mục
-- mỗi lần mở, nên thêm hoặc sửa mặt hàng là chứng từ chờ cập nhật theo.
create table trade_import_parked (
    id             bigserial primary key,
    company_id     int          not null references companies(id) on delete cascade,
    doc_type       varchar(4)   not null check (doc_type in ('MH', 'NK')),
    doc_no         varchar(30),
    doc_date       date         not null,
    partner_code   varchar(60)  not null default '',
    invoice_series varchar(30)  not null default '',
    invoice_no     varchar(60)  not null default '',
    rows           jsonb        not null,
    codes          jsonb        not null default '{}'::jsonb,
    file_name      varchar(255) not null default '',
    created_by     int          references users(id) on delete set null,
    created_at     timestamptz  not null default now(),
    updated_at     timestamptz  not null default now()
);
create unique index ux_trade_import_parked_no on trade_import_parked (company_id, doc_type, upper(doc_no)) where doc_no is not null;
create index ix_trade_import_parked_date on trade_import_parked (company_id, doc_date);
