-- Mua hàng: gợi ý đặt hàng theo tồn kho — tồn tối đa (đặt bù lên mức này) và nhà cung cấp thường mua của mặt hàng.
alter table items add column max_stock numeric(18,3) not null default 0;
alter table items add column supplier_id int references partners(id) on delete set null;
