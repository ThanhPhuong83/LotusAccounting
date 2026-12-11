-- 113: kho có TK kho riêng — kho hàng gửi bán đại lý (157), hàng mua đang đi đường (151)…: mọi bút toán kho của dòng hàng ở kho này dùng TK của kho thay
-- cho TK kho của mặt hàng; chuyển kho giữa hai kho khác TK ghi Nợ TK kho nhận / Có TK kho xuất theo giá xuất. partner_id: đại lý nhận bán (tham khảo).
alter table warehouses add column if not exists inventory_account varchar(20);
alter table warehouses add column if not exists partner_id int references partners(id);
