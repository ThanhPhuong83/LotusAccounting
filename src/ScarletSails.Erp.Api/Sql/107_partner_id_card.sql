-- 107: số CCCD / CMND của người bán là cá nhân (bảng kê thu mua hàng hoá, dịch vụ mua vào không có hoá đơn — mẫu 01/TNDN).
alter table partners add column if not exists id_card_no varchar(20);
