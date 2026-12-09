-- Email tóm tắt Việc cần làm mỗi sáng (thứ 2 – thứ 7): bật / giờ gửi theo đơn vị; mỗi người dùng tự tắt được; ngày đã gửi để không gửi hai lần.
alter table mail_settings add column todo_digest boolean not null default true;
alter table mail_settings add column todo_digest_hour int not null default 7 check (todo_digest_hour between 5 and 11);
alter table users add column todo_digest boolean not null default true;

create table todo_digest_runs (
    company_id int         not null references companies(id) on delete cascade,
    run_date   date        not null,
    sent       int         not null default 0,
    created_at timestamptz not null default now(),
    primary key (company_id, run_date)
);
