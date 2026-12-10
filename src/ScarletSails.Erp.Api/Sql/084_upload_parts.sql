-- 084: Gói hoá đơn mua lớn hơn giới hạn một lần gửi (nginx client_max_body_size 25m): web chia tệp nén thành nhiều phần ≤ 8 MB, gửi lần lượt
-- (/purchase-xml/upload-part), máy chủ giữ tạm từng phần ở đây; /purchase-xml/parse-batch nhận mã lần tải (upload), ghép đủ phần rồi đọc như gói thường
-- và xoá các phần. Phần bỏ dở quá 1 ngày tự xoá (mỗi lần gửi phần).
create table upload_parts (
    upload_id  uuid        not null,
    part       int         not null,
    company_id int         not null references companies(id) on delete cascade,
    user_id    int         not null,
    total      int         not null,
    file_name  text        not null,
    data       bytea       not null,
    created_at timestamptz not null default now(),
    primary key (upload_id, part)
);
create index ix_upload_parts_company on upload_parts (company_id, created_at);
