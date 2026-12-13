-- 178: căn cứ điều chỉnh / thay thế hoá đơn đã lập sai (điểm b khoản 1 Điều 10 Thông tư 91/2026/TT-BTC):
--   agreement = văn bản thoả thuận ghi rõ sai sót (người mua là tổ chức kinh tế, tổ chức khác, hộ / cá nhân kinh doanh);
--   notice    = đã thông báo cho người mua là cá nhân;
--   website   = đã thông báo trên trang thông tin điện tử của người bán (người mua là cá nhân);
--   platform  = mua bán trên sàn thương mại điện tử / nền tảng số (không bắt buộc thoả thuận).
-- Số / tên và ngày văn bản (thông báo) dùng lại einvoices.agreement_desc / agreement_date.
alter table einvoices add column if not exists buyer_ack_kind varchar(10)
    check (buyer_ack_kind is null or buyer_ack_kind in ('agreement', 'notice', 'website', 'platform'));
update einvoices set buyer_ack_kind = 'agreement' where buyer_ack_kind is null and agreement_desc is not null and kind <> 'original';
