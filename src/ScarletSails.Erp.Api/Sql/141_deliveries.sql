-- 141: phiếu giao hàng tách khỏi hoá đơn — phiếu xuất kho (XK) đánh dấu giao hàng: xuất kho theo giá vốn Nợ 157 (hàng đã giao chờ xuất hoá đơn) / Có 156,
-- gắn khách hàng và đơn đặt hàng; hoá đơn bán lập từ phiếu giao (trade_lines.delivery_line_id) không xuất kho lần nữa, giá vốn Nợ 632 / Có 157 đúng giá trị đã giao.
alter table vouchers add column if not exists is_delivery boolean not null default false;
alter table trade_lines add column if not exists delivery_line_id bigint references trade_lines(id);
create index if not exists ix_trade_lines_delivery on trade_lines (delivery_line_id) where delivery_line_id is not null;
