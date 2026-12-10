-- 081: Chứng từ chi phí mua hàng (CP) lập bằng ngoại tệ (cước vận tải quốc tế, phí giám định… người bán nước ngoài lập hoá đơn USD).
-- trade_costs.amount / vat_amount vẫn là VND (phân bổ vào giá kho, báo cáo); amount_fc / vat_amount_fc = số nguyên tệ theo hoá đơn của chi phí
-- (null với chứng từ VND, và với chi phí mua trên hoá đơn mua — chi phí trên hoá đơn mua luôn nhập VND).
alter table trade_costs add column amount_fc numeric(18,2);
alter table trade_costs add column vat_amount_fc numeric(18,2);
