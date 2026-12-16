-- 245: số dư đầu kỳ chi tiết theo vụ việc / công trình, mã thống kê, khoản mục phí (không bắt buộc). Số dư TK = tổng các dòng chi tiết.
alter table opening_balances add column if not exists job_id int references jobs(id);
alter table opening_balances add column if not exists stat_code_id int references stat_codes(id);
alter table opening_balances add column if not exists expense_item_id int references expense_items(id);
drop index if exists ux_opening_balances;
create unique index ux_opening_balances on opening_balances
    (company_id, account, coalesce(partner_id, 0), coalesce(job_id, 0), coalesce(stat_code_id, 0), coalesce(expense_item_id, 0));
