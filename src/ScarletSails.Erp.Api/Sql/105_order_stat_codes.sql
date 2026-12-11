-- Mã thống kê trên dòng đơn đặt hàng / báo giá / đơn mua — chuyển sang dòng hoá đơn khi lập hoá đơn từ đơn, sang đơn khi lập đơn từ báo giá.
alter table order_lines add column stat_code_id int references stat_codes(id);
