-- =====================================================================
-- 011_provision_accounts: tách TK 229 (dự phòng tổn thất tài sản) thành 4 TK cấp 2 để BCTC
-- trình bày đúng chỗ: 2291 → B01 mã 122, 2292 → 254, 2293 → 137, 2294 → 149.
-- Đơn vị đã hạch toán thẳng vào 229 (có số dư đầu kỳ / sổ cái) giữ nguyên, tự thêm TK con khi xử lý xong.
-- =====================================================================

insert into account_templates (template, code, name, parent_code, nature, track_partner)
select 'VN', x.code, x.name, '229', 'C', false
from (values ('2291', 'Dự phòng giảm giá chứng khoán kinh doanh'),
             ('2292', 'Dự phòng tổn thất đầu tư vào đơn vị khác'),
             ('2293', 'Dự phòng phải thu khó đòi'),
             ('2294', 'Dự phòng giảm giá hàng tồn kho')) x(code, name)
where exists (select 1 from account_templates where template = 'VN' and code = '229')
  and not exists (select 1 from account_templates t where t.template = 'VN' and t.code = x.code);

insert into accounts (company_id, code, name, parent_code, level, nature, track_partner)
select a.company_id, x.code, x.name, '229', a.level + 1, 'C', false
from accounts a
cross join (values ('2291', 'Dự phòng giảm giá chứng khoán kinh doanh'),
                   ('2292', 'Dự phòng tổn thất đầu tư vào đơn vị khác'),
                   ('2293', 'Dự phòng phải thu khó đòi'),
                   ('2294', 'Dự phòng giảm giá hàng tồn kho')) x(code, name)
where a.code = '229'
  and not exists (select 1 from accounts c where c.company_id = a.company_id and c.parent_code = '229')
  and not exists (select 1 from ledger_entries l where l.company_id = a.company_id and l.account = '229')
  and not exists (select 1 from opening_balances o where o.company_id = a.company_id and o.account = '229');
