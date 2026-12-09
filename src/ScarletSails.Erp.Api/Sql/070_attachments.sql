-- 070: Tệp đính kèm chứng từ (ảnh / PDF hoá đơn, hợp đồng, XML hoá đơn điện tử...).
-- Nội dung lưu trong CSDL (bảng riêng, không đọc khi liệt kê) → có sẵn trong bản sao lưu pg_dump, phân quyền theo đơn vị như chứng từ.
-- Xoá chứng từ thì xoá luôn tệp. Sau này gắn tệp cho đối tượng khác (đơn hàng, tài sản...) thì thêm cột khoá ngoại tương ứng.
create table attachments (
    id           bigserial primary key,
    company_id   int          not null references companies(id) on delete cascade,
    voucher_id   bigint       not null references vouchers(id) on delete cascade,
    file_name    varchar(255) not null,
    content_type varchar(100) not null,
    size_bytes   int          not null,
    sha256       char(64)     not null,
    uploaded_by  int references users(id),
    uploaded_at  timestamptz  not null default now()
);
create index ix_attachments_voucher on attachments (voucher_id);

create table attachment_data (
    attachment_id bigint primary key references attachments(id) on delete cascade,
    content       bytea not null
);
-- Ảnh / PDF đã nén sẵn: không nén lại khi lưu ngoài dòng (TOAST).
alter table attachment_data alter column content set storage external;
