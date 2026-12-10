-- =====================================================================
-- 094_order_promotions: dòng đơn đặt hàng / báo giá ghi chương trình khuyến mại (chiết khấu, hàng tặng giá 0) — lập hoá đơn từ đơn mang theo.
-- =====================================================================

alter table order_lines add column promotion_id int references promotions(id) on delete set null;
