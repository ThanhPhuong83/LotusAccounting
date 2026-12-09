-- =====================================================================
-- 075_loan_late_interest: lãi chậm trả trên tiền lãi khế ước vay — tiền lãi đến hạn theo lịch trả nợ mà chưa trả chịu lãi chậm trả
-- (%/năm, tối đa 10%/năm theo quy định cho vay của tổ chức tín dụng; trống = không tính). Trích lãi vay cuối tháng cộng khoản này.
-- =====================================================================

alter table loan_contracts add column late_interest_rate numeric(8,4) check (late_interest_rate >= 0 and late_interest_rate <= 10);
