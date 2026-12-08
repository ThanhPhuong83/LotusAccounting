-- =====================================================================
-- 018_payroll_emp_union: đoàn phí công đoàn người lao động đóng (trừ lương, Có 3388) tách khỏi khấu trừ khác.
-- HRM gửi qua POST /api/integrations/payroll trường emp_union (không gửi = 0, như trước).
-- =====================================================================

alter table payroll_batch_lines add column emp_union numeric(18,2) not null default 0;
