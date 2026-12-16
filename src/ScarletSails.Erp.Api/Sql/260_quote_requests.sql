-- 260: yêu cầu báo giá gửi nhà cung cấp theo đề nghị mua hàng — mỗi nhà cung cấp một dòng (gửi lại thì cập nhật); đã báo giá hay chưa tính theo báo giá NCC (orders kind 'RQ').
create table if not exists quote_requests (
    id            serial primary key,
    company_id    int          not null references companies(id) on delete cascade,
    request_id    int          not null references orders(id) on delete cascade,
    partner_id    int          not null references partners(id),
    emailed_to    varchar(200),                     -- trống = đưa bản in / gửi qua kênh khác
    reply_by      date         not null,
    payment_terms varchar(500),
    message       varchar(2000),
    sent_at       timestamptz  not null default now(),
    sent_by       int          references users(id) on delete set null,
    declined_at   timestamptz,
    decline_note  varchar(300),
    unique (request_id, partner_id)
);
create index if not exists ix_quote_requests_company on quote_requests (company_id, reply_by);

alter table mail_templates drop constraint if exists mail_templates_kind_check;
alter table mail_templates add constraint mail_templates_kind_check
    check (kind in ('debt-reminder', 'other-reminder', 'prepay-reminder', 'invoice-request', 'einvoice', 'order', 'quote-request'));
