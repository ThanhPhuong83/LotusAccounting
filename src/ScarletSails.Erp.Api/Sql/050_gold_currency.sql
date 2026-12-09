-- Vàng tiền tệ (TK 1113 / 1123) theo dõi như một loại tiền: số nguyên tệ = khối lượng theo đơn vị tính (chỉ, lượng…),
-- tỷ giá = giá vàng VNĐ cho một đơn vị (nhập ở Tiền tệ và tỷ giá) — chứng từ ghi được khối lượng, kiểm kê quỹ vàng (08b-TT)
-- và đánh giá lại cuối kỳ dùng chung cơ chế ngoại tệ.
alter table currencies add column kind varchar(10) not null default 'currency' check (kind in ('currency', 'gold'));
alter table currencies add column unit varchar(20);
alter table currencies add constraint currencies_gold_unit check (kind <> 'gold' or unit is not null);

insert into currencies (code, name, decimals, kind, unit) values ('XAU', 'Vàng miếng 99,99', 2, 'gold', 'chỉ') on conflict (code) do nothing;
