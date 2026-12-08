-- =====================================================================
-- 019_opening_lots: tồn kho đầu kỳ theo lô — mỗi mặt hàng × kho có thể nhiều dòng, mỗi dòng một lô (số lô, ngày nhập lô).
-- Dòng không ghi số lô vẫn như trước (một dòng gộp cho mặt hàng × kho).
-- Nhập trước xuất trước lấy các lô tồn đầu kỳ theo ngày nhập lô; đích danh chọn đúng lô.
-- =====================================================================

alter table item_openings add column lot_no varchar(60);
alter table item_openings add column lot_date date;

alter table item_openings drop constraint item_openings_company_id_item_id_warehouse_id_key;
create unique index ux_item_openings_lot on item_openings (company_id, item_id, warehouse_id, (coalesce(lot_no, '')));
