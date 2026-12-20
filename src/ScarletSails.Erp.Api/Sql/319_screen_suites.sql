-- 319: đánh dấu chức năng thuộc phân hệ nào (Kế toán, DMS, WMS, MES) theo đơn vị. Chỉ lưu chức năng đơn vị sửa khác mặc định:
-- {"inventory/items": ["acc", "wms"]}; mảng rỗng = không thuộc phân hệ nào. null = dùng mặc định (web/src/screens/suites.ts).
alter table companies add column if not exists screen_suites jsonb;
