-- =====================================================================
-- 314_dms_distributors: bán hàng hiện trường đợt 3 — nhà phân phối (bán qua nhà phân phối độc lập).
-- Nhà phân phối là khách hàng của đơn vị (bán sơ cấp có hoá đơn của đơn vị), phụ trách các khu vực bán hàng: điểm bán thuộc khu vực (khu vực gần nhất có nhà phân
-- phối, tính lên khu vực cha) là điểm bán của nhà phân phối. Đơn đặt tại điểm bán của nhà phân phối là đơn thứ cấp (không phải đơn bán của đơn vị): nhà phân phối
-- xác nhận, giao, ghi số thực giao và số hoá đơn của chính nhà phân phối. Tồn nhà phân phối theo dõi số lượng ngoài sổ sách: nhận hàng (nhà phân phối xác nhận hoá
-- đơn bán / phiếu trả lại của đơn vị) − bán cho điểm bán ± kiểm kê. Quyết toán hỗ trợ: khuyến mại trên đơn thứ cấp đã giao và thưởng trưng bày nhà phân phối trả
-- cho điểm bán → bảng đối chiếu theo kỳ → trừ trên hoá đơn bán kế tiếp của đơn vị cho nhà phân phối (chứng từ giảm giá gắn hoá đơn, như thưởng trưng bày 312).
-- =====================================================================

create table dms_distributors (
    id          serial primary key,
    company_id  int          not null references companies(id) on delete cascade,
    partner_id  int          not null references partners(id),
    safety_days int          not null default 7 check (safety_days between 0 and 90),
    sales_days  int          not null default 30 check (sales_days between 7 and 180),
    note        varchar(500),
    is_active   boolean      not null default true,
    created_at  timestamptz  not null default now(),
    unique (company_id, partner_id)
);

-- Khu vực phụ trách: mỗi khu vực tối đa một nhà phân phối; điểm bán thuộc nhà phân phối của khu vực gần nhất (chính khu vực, rồi khu vực cha…).
create table dms_distributor_areas (
    distributor_id int not null references dms_distributors(id) on delete cascade,
    area_id        int not null references dms_areas(id),
    primary key (distributor_id, area_id),
    unique (area_id)
);

-- Người của nhà phân phối: tài khoản ERP (quyền dms.npp) chỉ thấy dữ liệu của nhà phân phối mình.
create table dms_distributor_users (
    company_id     int not null references companies(id) on delete cascade,
    user_id        int not null references users(id) on delete cascade,
    distributor_id int not null references dms_distributors(id) on delete cascade,
    primary key (company_id, user_id)
);

-- Đơn thứ cấp: đơn của điểm bán gửi nhà phân phối. Giá, khuyến mại tính như đặt hàng (bảng giá theo kênh / khu vực, chương trình của đơn vị);
-- số lượng theo đơn vị tính chính (quantity), đơn vị tính phụ để hiển thị.
create table dms_npp_orders (
    id              serial primary key,
    company_id      int           not null references companies(id) on delete cascade,
    distributor_id  int           not null references dms_distributors(id),
    order_no        varchar(30)   not null,
    order_date      date          not null,
    delivery_date   date,
    partner_id      int           not null references partners(id),
    user_id         int references users(id),
    note            varchar(500),
    status          varchar(12)   not null default 'new' check (status in ('new', 'confirmed', 'delivered', 'cancelled')),
    goods_amount    numeric(18,2) not null default 0,
    discount_amount numeric(18,2) not null default 0,
    vat_amount      numeric(18,2) not null default 0,
    total_amount    numeric(18,2) not null default 0,
    delivered_total numeric(18,2),
    delivered_date  date,
    npp_invoice_no  varchar(50),
    confirmed_by    int references users(id),
    confirmed_at    timestamptz,
    delivered_by    int references users(id),
    delivered_at    timestamptz,
    cancel_reason   varchar(500),
    cancelled_by    int references users(id),
    cancelled_at    timestamptz,
    created_at      timestamptz   not null default now(),
    unique (company_id, order_no)
);
create index ix_dms_npp_orders_dist on dms_npp_orders (distributor_id, status, order_date);

create table dms_npp_order_lines (
    id            serial primary key,
    order_id      int           not null references dms_npp_orders(id) on delete cascade,
    line_no       int           not null,
    item_id       int           not null references items(id),
    quantity      numeric(18,3) not null check (quantity > 0),
    uom           varchar(20),
    uom_quantity  numeric(18,3),
    unit_price    numeric(18,2) not null default 0,
    amount        numeric(18,2) not null default 0,
    discount_rate numeric(9,4),
    discount      numeric(18,2) not null default 0,
    vat_rate      numeric(5,2),
    vat           numeric(18,2) not null default 0,
    promotion_id  int references promotions(id),
    gift          boolean       not null default false,
    delivered_qty numeric(18,3) check (delivered_qty >= 0),
    unique (order_id, line_no)
);
create index ix_dms_npp_order_lines_promo on dms_npp_order_lines (promotion_id) where promotion_id is not null;

alter table dms_visits add column if not exists npp_order_id int references dms_npp_orders(id) on delete set null;
alter table dms_visits add constraint ck_dms_visits_one_order check (order_id is null or npp_order_id is null);

-- Nhận hàng: nhà phân phối xác nhận hoá đơn bán (HD) / phiếu hàng bán bị trả lại (TL) của đơn vị đã ghi sổ — số lượng vào / ra tồn nhà phân phối.
create table dms_npp_receipts (
    id             serial primary key,
    company_id     int         not null references companies(id) on delete cascade,
    distributor_id int         not null references dms_distributors(id),
    voucher_id     bigint      not null references vouchers(id) unique,
    received_date  date        not null,
    confirmed_by   int references users(id),
    created_at     timestamptz not null default now()
);

-- Kiểm kê của nhà phân phối: số sổ lúc kiểm, số đếm.
create table dms_npp_counts (
    id             serial primary key,
    company_id     int          not null references companies(id) on delete cascade,
    distributor_id int          not null references dms_distributors(id),
    count_date     date         not null,
    note           varchar(500),
    created_by     int references users(id),
    created_at     timestamptz  not null default now()
);
create table dms_npp_count_lines (
    count_id    int           not null references dms_npp_counts(id) on delete cascade,
    item_id     int           not null references items(id),
    system_qty  numeric(18,3) not null,
    counted_qty numeric(18,3) not null check (counted_qty >= 0),
    primary key (count_id, item_id)
);

-- Sổ tồn nhà phân phối (số lượng theo đơn vị tính chính, có dấu): nhận (+), trả lại đơn vị (−), bán cho điểm bán (−), kiểm kê (± chênh lệch).
create table dms_npp_stock (
    id             bigserial primary key,
    company_id     int           not null references companies(id) on delete cascade,
    distributor_id int           not null references dms_distributors(id),
    item_id        int           not null references items(id),
    move_date      date          not null,
    kind           varchar(10)   not null check (kind in ('receipt', 'return', 'sale', 'count')),
    quantity       numeric(18,3) not null,
    receipt_id     int references dms_npp_receipts(id) on delete cascade,
    npp_order_id   int references dms_npp_orders(id) on delete cascade,
    count_id       int references dms_npp_counts(id) on delete cascade
);
create index ix_dms_npp_stock on dms_npp_stock (distributor_id, item_id, move_date);

-- Thưởng trưng bày của điểm bán thuộc nhà phân phối: nhà phân phối trả cho điểm bán, đơn vị quyết toán lại với nhà phân phối.
alter table dms_display_rewards add column if not exists distributor_id int references dms_distributors(id);

-- Quyết toán hỗ trợ với nhà phân phối: bảng đối chiếu theo kỳ (nháp) → trừ trên hoá đơn bán của đơn vị cho nhà phân phối (chứng từ giảm giá gắn hoá đơn).
create table dms_npp_settlements (
    id              serial primary key,
    company_id      int           not null references companies(id) on delete cascade,
    distributor_id  int           not null references dms_distributors(id),
    period_from     date          not null,
    period_to       date          not null,
    status          varchar(10)   not null default 'draft' check (status in ('draft', 'done')),
    discount_amount numeric(18,2) not null default 0,
    gift_amount     numeric(18,2) not null default 0,
    display_amount  numeric(18,2) not null default 0,
    total_amount    numeric(18,2) not null default 0,
    account         varchar(20),
    invoice_id      bigint references vouchers(id),
    voucher_id      bigint references vouchers(id) on delete set null,
    note            varchar(500),
    created_by      int references users(id),
    created_at      timestamptz   not null default now(),
    done_by         int references users(id),
    done_at         timestamptz,
    check (period_to >= period_from)
);
create index ix_dms_npp_settlements_voucher on dms_npp_settlements (voucher_id) where voucher_id is not null;

create table dms_npp_settlement_lines (
    id                serial primary key,
    settlement_id     int           not null references dms_npp_settlements(id) on delete cascade,
    kind              varchar(10)   not null check (kind in ('discount', 'gift', 'display')),
    npp_order_line_id int references dms_npp_order_lines(id),
    reward_id         int references dms_display_rewards(id),
    item_id           int references items(id),
    quantity          numeric(18,3),
    unit_price        numeric(18,2),
    amount            numeric(18,2) not null,
    promotion_id      int references promotions(id),
    note              varchar(300)
);
-- Một dòng đơn / một lần thưởng chỉ nằm trong một bảng đối chiếu.
create unique index ux_dms_npp_settle_line on dms_npp_settlement_lines (npp_order_line_id) where npp_order_line_id is not null;
create unique index ux_dms_npp_settle_reward on dms_npp_settlement_lines (reward_id) where reward_id is not null;

-- Đơn của lần ghé (đơn bán của đơn vị hoặc đơn thứ cấp của nhà phân phối) — chỉ số, lịch sử dùng chung. Trạng thái đơn thứ cấp quy về open / done / cancelled.
create or replace view dms_visit_orders as
select v.id as visit_id, o.id, 'SO'::varchar(3) as source, o.order_no, o.order_date, o.status, o.total_amount, o.exchange_rate
from dms_visits v join orders o on o.id = v.order_id
union all
select v.id, n.id, 'NPP', n.order_no, n.order_date,
       case n.status when 'cancelled' then 'cancelled' when 'delivered' then 'done' else 'open' end,
       coalesce(n.delivered_total, n.total_amount), 1::numeric
from dms_visits v join dms_npp_orders n on n.id = v.npp_order_id;
