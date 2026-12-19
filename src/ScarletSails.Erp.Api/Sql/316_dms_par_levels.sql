-- 316: tồn chuẩn (mức hàng cần có trên kệ) theo loại điểm bán, riêng từng điểm bán; gợi ý số đặt trên điện thoại = tồn chuẩn − số đếm trên kệ.
--   Dòng riêng của điểm bán thay dòng của loại điểm bán (0 = điểm này không cần mặt hàng đó).
create table dms_par_levels (
    id             serial primary key,
    company_id     int           not null references companies(id) on delete cascade,
    outlet_type_id int references dms_outlet_types(id) on delete cascade,
    partner_id     int references dms_outlets(partner_id) on delete cascade,
    item_id        int           not null references items(id) on delete cascade,
    par_qty        numeric(18,3) not null check (par_qty >= 0),
    check (num_nonnulls(outlet_type_id, partner_id) = 1)
);
create unique index ux_dms_par_type on dms_par_levels (outlet_type_id, item_id) where outlet_type_id is not null;
create unique index ux_dms_par_outlet on dms_par_levels (partner_id, item_id) where partner_id is not null;
create index ix_dms_par_company on dms_par_levels (company_id);

-- Tồn chuẩn tại lúc đếm (đổi tồn chuẩn sau đó không làm đổi lần ghé cũ).
alter table dms_visit_stock add column par_qty numeric(18,3);
