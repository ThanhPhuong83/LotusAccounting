-- =====================================================================
-- 009_trade_completion: phần còn lại của đợt mua bán kho.
--  * Bảng giá theo khách / nhà cung cấp, theo số lượng tối thiểu, theo loại tiền và thời hạn.
--  * Dòng nguồn của dòng hàng (source_line_id):
--      - hàng bán trả lại (TL) → dòng hoá đơn bán; trả lại hàng mua (TM) → dòng hoá đơn mua;
--      - chi phí mua về sau (CP) → dòng hàng nhập kho được cộng chi phí;
--      - xuất hàng tính giá đích danh → dòng nhập (lô) hoặc tồn đầu kỳ (source_opening_id).
--  * Phương pháp tính giá xuất theo mặt hàng: bình quân (mặc định), nhập trước xuất trước, đích danh.
--  * Thuế GTGT của chi phí mua (chứng từ CP).
--  * Đơn hàng bằng ngoại tệ.
-- =====================================================================

create table price_lists (
    id          serial primary key,
    company_id  int           not null references companies(id) on delete cascade,
    code        varchar(30)   not null,
    name        varchar(200)  not null,
    side        varchar(10)   not null check (side in ('sale', 'purchase')),
    partner_id  int references partners(id),            -- null = áp cho mọi khách / nhà cung cấp
    currency    varchar(3)    not null default 'VND',
    valid_from  date,
    valid_to    date,
    note        text,
    is_active   boolean       not null default true,
    unique (company_id, code),
    check (valid_to is null or valid_from is null or valid_to >= valid_from)
);

create table price_list_items (
    id            bigserial primary key,
    price_list_id int           not null references price_lists(id) on delete cascade,
    item_id       int           not null references items(id),
    min_qty       numeric(18,3) not null default 0 check (min_qty >= 0),
    price         numeric(18,2) not null check (price >= 0),
    discount_rate numeric(5,2)  not null default 0 check (discount_rate between 0 and 100),
    unique (price_list_id, item_id, min_qty)
);
create index ix_price_list_items_item on price_list_items (item_id);

alter table items add column cost_method varchar(10) not null default 'average'
    check (cost_method in ('average', 'fifo', 'specific'));

-- Không cascade: chứng từ có dòng đang được tham chiếu phải gỡ chứng từ tham chiếu trước (phần mềm báo rõ).
alter table trade_lines add column source_line_id bigint references trade_lines(id);
alter table trade_lines add column source_opening_id int references item_openings(id);
create index ix_trade_lines_source on trade_lines (source_line_id) where source_line_id is not null;
create index ix_trade_lines_source_opening on trade_lines (source_opening_id) where source_opening_id is not null;

alter table trade_costs add column vat_rate numeric(5,2);
alter table trade_costs add column vat_amount numeric(18,2) not null default 0;

alter table orders add column currency varchar(3) not null default 'VND';
alter table orders add column exchange_rate numeric(18,4) not null default 1;
