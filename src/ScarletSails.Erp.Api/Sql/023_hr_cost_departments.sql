-- =====================================================================
-- 023_hr_cost_departments: chi phí nhân sự từ HRM chia theo bộ phận (mã trung tâm chi phí HRM).
-- Khai TK chi phí theo loại × bộ phận; dòng không ghi bộ phận = mặc định của loại (dùng khi bộ phận chưa khai).
-- =====================================================================

alter table hr_cost_mappings add column department varchar(150);
alter table hr_cost_mappings drop constraint hr_cost_mappings_company_id_category_key;
create unique index ux_hr_cost_mappings on hr_cost_mappings (company_id, category, (upper(trim(coalesce(department, '')))));

alter table hr_cost_batch_lines add column department varchar(150);
