-- =====================================================================
-- 010_lots_and_late_costs: hoàn tất phần còn lại của đợt mua bán kho.
--  * Chi phí mua về sau (CP) phân bổ cho phần hàng đã xuất bán trước khi có chi phí: hạch toán thẳng vào giá vốn.
--      trade_lines.sold_qty      — số lượng của dòng nhập nguồn đã xuất trước chứng từ CP (lúc tính);
--      trade_lines.expensed_cost — phần chi phí của dòng vào giá vốn (632); phần còn lại (extra_cost − expensed_cost) vào kho.
--  * Tồn theo lô × kho của hàng tính giá đích danh (chuyển kho mang theo lô).
-- =====================================================================

alter table trade_lines add column sold_qty      numeric(18,3) not null default 0;
alter table trade_lines add column expensed_cost numeric(18,2) not null default 0;

-- Biến động số lượng theo lô và kho (lô = dòng nhập MH/NK/TL đã ghi sổ hoặc tồn đầu kỳ).
--  + nhập lô (ở kho của dòng nhập / kho tồn đầu kỳ)
--  + chuyển kho đã ghi sổ vào kho nhận
--  − chuyển kho ra kho xuất, xuất bán / xuất kho / trả lại hàng mua chỉ ra lô (kể cả chứng từ chưa ghi sổ: giữ chỗ)
-- move_voucher_id: chứng từ gây biến động (null với tồn đầu kỳ) — để loại chính chứng từ đang sửa.
create view lot_moves as
    select v.company_id, t.item_id, t.id as lot_line_id, null::int as lot_opening_id, t.warehouse_id,
           t.quantity, v.id as move_voucher_id
    from trade_lines t join vouchers v on v.id = t.voucher_id
    where v.voucher_type in ('MH', 'NK', 'TL') and v.status = 'posted' and t.warehouse_id is not null
    union all
    select o.company_id, o.item_id, null, o.id, o.warehouse_id, o.quantity, null
    from item_openings o
    where o.quantity > 0
    union all
    select v.company_id, t.item_id, t.source_line_id, t.source_opening_id, t.to_warehouse_id, t.quantity, v.id
    from trade_lines t join vouchers v on v.id = t.voucher_id
    where v.voucher_type = 'CK' and v.status = 'posted' and (t.source_line_id is not null or t.source_opening_id is not null)
    union all
    select v.company_id, t.item_id, t.source_line_id, t.source_opening_id, t.warehouse_id, -t.quantity, v.id
    from trade_lines t join vouchers v on v.id = t.voucher_id
    where v.voucher_type in ('CK', 'HD', 'XK', 'TM') and (t.source_line_id is not null or t.source_opening_id is not null);
