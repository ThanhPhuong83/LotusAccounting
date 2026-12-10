-- =====================================================================
-- 095_consolidation_equity_method: công ty liên kết / liên doanh hợp nhất theo phương pháp vốn chủ sở hữu (method = 'equity'): không cộng báo cáo
-- của công ty liên kết, khoản đầu tư (252) điều chỉnh theo phần sở hữu trong thay đổi vốn chủ sở hữu sau ngày mua; B02 chỉ tiêu 24.
-- =====================================================================

alter table consolidation_links add column method varchar(10) not null default 'full' check (method in ('full', 'equity'));
