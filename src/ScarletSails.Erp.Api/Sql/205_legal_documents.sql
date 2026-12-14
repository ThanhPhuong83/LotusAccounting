-- 205: Văn bản pháp luật + soát tham số. legal_documents dùng chung mọi đơn vị (quản trị hệ thống nhập / cập nhật — phần mềm không tự tải văn bản).
-- legal_param_reviews: lần soát từng tham số phụ thuộc quy định (tham số có sẵn trong phần mềm — mã theo danh mục LegalParams — hoặc mục tự thêm mã "user.*"):
-- văn bản làm căn cứ, chu kỳ soát (tháng), lần soát gần nhất, hạn soát tiếp, ghi chú.
create table legal_documents (
    id              serial primary key,
    doc_no          varchar(60)  not null,
    title           varchar(300) not null,
    doc_type        varchar(20)  not null check (doc_type in ('law', 'decree', 'circular', 'decision', 'resolution', 'dispatch', 'standard', 'other')),
    issuer          varchar(150),
    issued_on       date,
    effective_from  date,
    effective_to    date,
    status          varchar(12)  not null default 'active' check (status in ('draft', 'active', 'amended', 'replaced', 'expired')),
    replaced_by     int references legal_documents(id) on delete set null,
    url             varchar(500),
    summary         text,
    areas           text[]       not null default '{}',
    created_by      int references users(id) on delete set null,
    created_at      timestamptz  not null default now(),
    updated_at      timestamptz  not null default now(),
    unique (doc_no)
);

create table legal_param_reviews (
    param_code       varchar(60)  primary key,
    label            varchar(200),
    area             varchar(30),
    current_value    varchar(300),
    legal_document_id int references legal_documents(id) on delete set null,
    review_months    int          not null default 12 check (review_months between 1 and 60),
    reviewed_at      timestamptz,
    reviewed_by      int references users(id) on delete set null,
    next_review_on   date,
    note             text,
    updated_at       timestamptz  not null default now()
);

create trigger trg_change_log after insert or update or delete on legal_documents
    for each row execute function erp_change_log('id', '', '');
create trigger trg_change_log after insert or update or delete on legal_param_reviews
    for each row execute function erp_change_log('param_code', '', '');
