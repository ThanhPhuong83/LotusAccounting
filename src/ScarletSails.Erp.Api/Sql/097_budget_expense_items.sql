-- =====================================================================
-- 097_budget_expense_items: dòng ngân sách / kế hoạch theo khoản mục phí (quản trị phí, 096) — so sánh thực hiện theo khoản mục (gồm khoản mục con).
-- =====================================================================

alter table budget_lines add column expense_item_id int references expense_items(id);
