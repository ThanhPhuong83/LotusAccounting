-- =====================================================================
-- 026_voucher_reversal: bút toán huỷ (đảo) — phiếu kế toán ghi ngược Nợ / Có của một chứng từ đã ghi sổ, mỗi chứng từ huỷ một lần.
-- =====================================================================

alter table vouchers add column reversal_of bigint references vouchers(id) on delete set null;
create unique index ux_vouchers_reversal_of on vouchers (reversal_of) where reversal_of is not null;
