-- Ngày trả lương hằng tháng (lương tháng M trả ngày này của tháng M + 1): dùng cho Dự báo dòng tiền.
alter table company_settings add column payroll_pay_day int not null default 10 check (payroll_pay_day between 1 and 31);
