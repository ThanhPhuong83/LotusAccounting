-- =====================================================================
-- 152_service_contract_revenue: phí hợp đồng dịch vụ (146) ghi doanh thu qua doanh thu chưa thực hiện (143).
--   service_contracts.revenue_account: có = phí hợp đồng phân bổ dần vào TK doanh thu này theo thời hạn hợp đồng (Nợ 3387 / Có TK này ở cuối kỳ); null = không.
--   service_contracts.invoice_voucher_id: chứng từ ghi nhận phí (hoá đơn / phiếu thu ghi Có 3387) — chứng từ gốc của khoản phân bổ.
--   deferred_revenues.service_contract_id: khoản doanh thu chưa thực hiện do hợp đồng dịch vụ tự lập (mỗi hợp đồng một khoản) — sửa trên hợp đồng.
-- =====================================================================

alter table service_contracts add column if not exists revenue_account varchar(20);
alter table service_contracts add column if not exists invoice_voucher_id bigint references vouchers(id) on delete set null;
alter table deferred_revenues add column if not exists service_contract_id int references service_contracts(id);
create unique index if not exists ux_deferred_revenues_service_contract on deferred_revenues (service_contract_id) where service_contract_id is not null;
