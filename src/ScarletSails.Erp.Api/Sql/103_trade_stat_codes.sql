-- =====================================================================
-- 103_trade_stat_codes: mã thống kê trên dòng chứng từ mua / bán / kho (hoá đơn bán, mua, trả lại, nhập / xuất / chuyển kho, chi phí mua) —
-- mang xuống mọi bút toán của dòng (doanh thu, giá vốn, thuế, kho, chi phí mua phân bổ) và sổ cái như dòng chứng từ tiền (102).
-- =====================================================================

alter table trade_lines add column stat_code_id int references stat_codes(id);
