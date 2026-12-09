-- =====================================================================
-- 066_fx_book_base: tỷ giá ghi sổ — tính lại được khi sửa chứng từ cũ.
-- fx_base_vnd: VND của dòng theo tỷ giá chứng từ, trước khi quy đổi bên Nợ phải trả / bên Có tiền, phải thu theo tỷ giá ghi sổ
-- (null = dòng chưa qua tỷ giá ghi sổ: amount_vnd là VND theo tỷ giá chứng từ). Áp cho cả chứng từ mua, bán (bút toán từ dòng hàng).
-- =====================================================================

alter table voucher_lines add column fx_base_vnd numeric(18,2);
