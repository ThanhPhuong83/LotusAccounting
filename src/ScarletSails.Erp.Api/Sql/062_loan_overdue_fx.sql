-- =====================================================================
-- 062_loan_overdue_fx: lãi quá hạn khế ước vay — lãi suất áp dụng cho dư nợ gốc bị quá hạn (%/năm; trống = 150% lãi suất trong hạn).
-- Trích lãi vay cuối tháng cộng phần chênh lãi quá hạn trên gốc quá hạn theo lịch trả nợ; khế ước ngoại tệ trích lãi theo nguyên tệ (335 có nguyên tệ,
-- đánh giá lại cuối kỳ như khoản phải trả ngoại tệ).
-- =====================================================================

alter table loan_contracts add column overdue_rate numeric(8,4) check (overdue_rate >= 0);
