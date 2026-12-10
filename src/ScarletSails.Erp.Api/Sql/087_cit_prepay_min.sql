-- =====================================================================
-- 087_cit_prepay_min: tỷ lệ tối thiểu số thuế TNDN tạm nộp 4 quý so với số phải nộp theo quyết toán năm (mặc định 80%).
-- Tạm nộp thấp hơn tỷ lệ này: phần thiếu tính tiền chậm nộp từ ngày tiếp theo hạn tạm nộp quý 4 (30/01 năm sau), không chờ hạn quyết toán.
-- =====================================================================

alter table company_settings add column cit_prepay_min_percent numeric(5,2) not null default 80
    check (cit_prepay_min_percent between 0 and 100);
