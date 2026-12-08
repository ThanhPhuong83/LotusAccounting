-- =====================================================================
-- 007_accounting_completion: hoàn thiện kế toán.
--  * Khấu hao theo ngày cho tài sản tăng/giảm giữa tháng (tuỳ từng tài sản).
--  * Chứng từ ghi tăng (TS) / ghi giảm (GG) tài sản do phần mềm lập từ màn tài sản.
--  * Thuế suất + giá trị chưa thuế trên dòng hạch toán thuế GTGT ghi tay (phiếu chi, phiếu kế toán…).
-- =====================================================================

alter table fixed_assets add column prorate_by_day boolean not null default false;
alter table fixed_assets add column increase_voucher_id bigint references vouchers(id) on delete set null;
alter table fixed_assets add column disposal_voucher_id bigint references vouchers(id) on delete set null;

alter table voucher_lines add column vat_rate numeric(5,2);
alter table voucher_lines add column vat_base numeric(18,2);   -- giá trị chưa thuế, VND
