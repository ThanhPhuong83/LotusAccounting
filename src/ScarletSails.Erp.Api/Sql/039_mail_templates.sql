-- Mẫu thư do đơn vị tự soạn (văn bản + trường {{...}}). debt-reminder: thư nhắc nợ quá hạn, nhiều mức theo số ngày quá hạn (min_days).
create table mail_templates (
    company_id int          not null references companies(id) on delete cascade,
    kind       varchar(30)  not null check (kind in ('debt-reminder')),
    min_days   int          not null default 0 check (min_days between 0 and 3650),
    subject    varchar(300) not null,
    body       text         not null check (length(body) <= 20000),
    updated_by int,
    updated_at timestamptz  not null default now(),
    primary key (company_id, kind, min_days)
);
