-- =====================================================================
-- 091_promotions: chương trình khuyến mại bán hàng (C6) — trong khoảng ngày, nhóm khách (trống = mọi khách), phạm vi hàng mua (một mặt hàng /
-- một nhóm hàng / mọi hàng), điều kiện số lượng / tiền hàng tối thiểu; ưu đãi: chiết khấu %, giảm tiền trên hoá đơn, tặng hàng (mua đủ per_qty
-- tặng gift_qty). Hoá đơn bán / đơn bán ghi dòng nào được khuyến mại (promotion_id) — hàng tặng là dòng giá 0.
-- =====================================================================

create table promotions (
    id               serial primary key,
    company_id       int           not null references companies(id) on delete cascade,
    code             varchar(30)   not null,
    name             varchar(200)  not null,
    valid_from       date          not null,
    valid_to         date          not null,
    partner_group_id int references partner_groups(id),
    item_id          int references items(id),
    item_group_id    int references item_groups(id),
    min_qty          numeric(18,3) not null default 0 check (min_qty >= 0),
    min_amount       numeric(18,2) not null default 0 check (min_amount >= 0),
    kind             varchar(10)   not null check (kind in ('percent', 'amount', 'gift')),
    discount_rate    numeric(5,2),
    discount_amount  numeric(18,2),
    gift_item_id     int references items(id),
    gift_qty         numeric(18,3),
    per_qty          numeric(18,3),
    note             text,
    is_active        boolean       not null default true,
    unique (company_id, code),
    check (valid_to >= valid_from),
    check (item_id is null or item_group_id is null)
);

alter table trade_lines add column promotion_id int references promotions(id) on delete set null;
create index ix_trade_lines_promotion on trade_lines (promotion_id) where promotion_id is not null;
