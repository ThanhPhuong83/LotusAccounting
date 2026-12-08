-- Dự án: dự toán chi phí cả đời dự án theo TK (cấp tổng hợp hoặc chi tiết) — so sánh với thực hiện luỹ kế, tính tỷ lệ hoàn thành theo chi phí.
create table job_estimates (
    id          serial primary key,
    company_id  int            not null references companies(id) on delete cascade,
    job_id      int            not null references jobs(id) on delete cascade,
    account     varchar(20)    not null,
    amount      numeric(18,2)  not null check (amount >= 0),
    note        text,
    unique (job_id, account)
);
create index job_estimates_company_idx on job_estimates(company_id, job_id);
