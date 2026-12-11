-- 115: thuế GTGT nộp thay nhà thầu — khấu trừ ngay khi lập (now) hoặc khi đã nộp thuế (paid): chứng từ thuế nhà thầu chưa ghi Nợ 1331; khi có chứng từ nộp thuế
-- lập chứng từ khấu trừ Nợ 1331 / Có 331 (số chứng từ nộp thuế làm số hoá đơn trên bảng kê mua vào, kỳ của ngày nộp).
alter table contractor_taxes add column if not exists deduct_when varchar(5) not null default 'now' check (deduct_when in ('now', 'paid'));
alter table contractor_taxes add column if not exists deduct_voucher_id bigint references vouchers(id) on delete set null;
alter table contractor_taxes add column if not exists deduct_date date;
alter table contractor_taxes add column if not exists tax_receipt_no varchar(50);
