-- 114: giảm giá hàng bán — chứng từ hàng bán bị trả lại (TL) đánh dấu chỉ giảm giá (hoá đơn điều chỉnh giảm, chiết khấu sau bán): không nhập lại kho, không
-- đảo giá vốn; Nợ 5213 / Có 131, Nợ 33311 / Có 131. Báo cáo theo số lượng không trừ số lượng của chứng từ này.
alter table vouchers add column if not exists price_only boolean not null default false;
