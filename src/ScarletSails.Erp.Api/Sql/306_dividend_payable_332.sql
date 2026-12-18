-- =====================================================================
-- 306_dividend_payable_332: TK 332 "Phải trả cổ tức, lợi nhuận" (Thông tư 99/2025/TT-BTC, thay TT200 từ 01/01/2026).
--   Chia cổ tức / lợi nhuận: Nợ 421 / Có 332; trả: Nợ 332 / Có 111, 112 → B03 dòng [36] "Cổ tức, lợi nhuận đã trả cho chủ sở hữu".
--   Theo dõi theo từng chủ sở hữu (đối tượng). B01: dư Có ở [319] phải trả ngắn hạn khác, dư Nợ ở [136] phải thu ngắn hạn khác.
--   Thêm vào mẫu và mọi đơn vị chưa có TK 332 (đơn vị đã tự mở TK 332 giữ nguyên).
-- =====================================================================

insert into account_templates (template, code, name, parent_code, nature, track_partner)
select 'VN', '332', 'Phải trả cổ tức, lợi nhuận', null, 'B', true
where not exists (select 1 from account_templates where template = 'VN' and code = '332');

insert into accounts (company_id, code, name, parent_code, level, nature, track_partner)
select c.id, '332', 'Phải trả cổ tức, lợi nhuận', null, 1, 'B', true
from companies c
where not exists (select 1 from accounts a where a.company_id = c.id and a.code = '332');
