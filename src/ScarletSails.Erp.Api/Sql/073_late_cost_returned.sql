-- =====================================================================
-- 073_late_cost_returned: chi phí mua về sau (CP) cho dòng nhập tính giá nhập trước xuất trước đã trả lại nhà cung cấp một phần.
--  trade_lines.returned_qty — (dòng của chứng từ CP) số lượng dòng nhập nguồn đã trả lại nhà cung cấp theo dòng gốc trước chứng từ CP
--      (phần cuối lô). Nằm trong sold_qty (sold_qty = đã xuất ở đầu lô + đã trả lại ở cuối lô): phần chi phí của số này vào giá vốn,
--      phần vào kho chỉ rải cho hàng còn trong kho giữa hai phần đó.
-- =====================================================================

alter table trade_lines add column returned_qty numeric(18,3) not null default 0;
