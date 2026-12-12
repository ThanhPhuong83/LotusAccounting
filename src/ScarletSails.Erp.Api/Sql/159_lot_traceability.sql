-- =====================================================================
-- 159_lot_traceability: truy xuất lô và thu hồi sản phẩm.
--   * Mặt hàng "theo dõi lô" (items.track_lot) — tách khỏi cách tính giá: phiếu nhập (mua, nhập khác, hàng bán trả lại, tồn đầu kỳ) ghi số lô
--     (để trống thì tự sinh theo mẫu của đơn vị), mọi phiếu xuất / chuyển kho / trả lại hàng mua chọn lô (dòng nhập hoặc tồn đầu kỳ — như hàng đích danh);
--     giá vốn vẫn theo cách tính giá của mặt hàng. Chỉ bật / tắt khi mặt hàng chưa có phát sinh kho.
--   * Mẫu số lô tự sinh: tiền tố + phần ngày (theo ngày nhập) + số tự tăng (đếm theo đơn vị × tiền tố + phần ngày).
--   * Lô thành phẩm theo lần báo hoàn thành lệnh sản xuất (số lô, hạn dùng); tính giá thành tách dòng nhập kho theo lần hoàn thành
--     (trade_lines.completion_id). Lệnh lắp ráp / tháo dỡ ghi số lô, hạn dùng của hàng nhập (hàng chính khi lắp ráp, linh kiện khi tháo dỡ).
--   * Hồ sơ thu hồi: lô bị thu hồi (lô gốc + lô thành phẩm làm từ lô gốc + lô hàng khách trả lại), khách hàng đã nhận hàng cần thu hồi
--     (trạng thái liên hệ; số đã trả lại tính từ phiếu hàng bán bị trả lại), chặn bán / giao / đưa vào sản xuất lô đang thu hồi.
--     Lô gắn theo (mặt hàng, số lô) — lô không có số (hàng đích danh cũ) theo (chứng từ, số dòng) hoặc tồn đầu kỳ: dòng hàng lập lại khi sửa chứng từ.
-- =====================================================================

alter table items add column if not exists track_lot boolean not null default false;

alter table company_settings add column if not exists lot_no_prefix varchar(10) not null default 'L';
alter table company_settings add column if not exists lot_no_date varchar(8) not null default 'yyMM'
    check (lot_no_date in ('none', 'yy', 'yyyy', 'yyMM', 'yyyyMM', 'yyMMdd'));
alter table company_settings add column if not exists lot_no_digits int not null default 4 check (lot_no_digits between 2 and 8);

create table if not exists lot_no_counters (
    company_id int         not null references companies(id) on delete cascade,
    period     varchar(30) not null,
    last_no    int         not null,
    primary key (company_id, period)
);

alter table production_completions add column if not exists lot_no varchar(60);
alter table production_completions add column if not exists expiry_date date;
alter table trade_lines add column if not exists completion_id int references production_completions(id) on delete set null;
create index if not exists ix_trade_lines_completion on trade_lines(completion_id) where completion_id is not null;

alter table assembly_orders add column if not exists lot_no varchar(60);
alter table assembly_orders add column if not exists expiry_date date;
alter table assembly_order_lines add column if not exists lot_no varchar(60);
alter table assembly_order_lines add column if not exists expiry_date date;

create index if not exists ix_trade_lines_item_lot on trade_lines(item_id, lot_no) where lot_no is not null;

create table if not exists lot_recalls (
    id           serial primary key,
    company_id   int          not null references companies(id) on delete cascade,
    recall_no    varchar(20)  not null,
    recall_date  date         not null,
    item_id      int          not null references items(id),
    lot_no       varchar(60)  not null,
    reason       varchar(500) not null,
    description  text,
    block_lots   boolean      not null default true,
    status       varchar(10)  not null default 'open' check (status in ('open', 'closed')),
    closed_date  date,
    close_note   varchar(500),
    closed_by    int,
    created_by   int,
    created_at   timestamptz  not null default now(),
    updated_by   int,
    updated_at   timestamptz,
    unique (company_id, recall_no),
    check ((status = 'closed') = (closed_date is not null))
);

create table if not exists lot_recall_lots (
    id         bigserial primary key,
    recall_id  int         not null references lot_recalls(id) on delete cascade,
    item_id    int         not null references items(id),
    lot_no     varchar(60),
    voucher_id bigint      references vouchers(id) on delete cascade,
    line_no    int,
    opening_id int         references item_openings(id) on delete cascade,
    relation   varchar(10) not null check (relation in ('root', 'derived', 'returned')),
    depth      int         not null default 0,
    included   boolean     not null default true,
    check (lot_no is not null or (voucher_id is not null and line_no is not null) or opening_id is not null)
);
create index if not exists ix_lot_recall_lots_recall on lot_recall_lots(recall_id);
create index if not exists ix_lot_recall_lots_item on lot_recall_lots(item_id, lot_no);
create index if not exists ix_lot_recall_lots_voucher on lot_recall_lots(voucher_id) where voucher_id is not null;

create table if not exists lot_recall_customers (
    id            bigserial primary key,
    recall_id     int           not null references lot_recalls(id) on delete cascade,
    partner_id    int           references partners(id),
    voucher_id    bigint        references vouchers(id) on delete set null,
    line_no       int,
    item_id       int           not null references items(id),
    lot_no        varchar(60),
    sale_date     date          not null,
    quantity      numeric(18,3) not null,
    status        varchar(10)   not null default 'pending' check (status in ('pending', 'notified', 'returned', 'closed')),
    notified_date date,
    contact       varchar(200),
    note          varchar(500),
    updated_by    int,
    updated_at    timestamptz
);
create index if not exists ix_lot_recall_customers_recall on lot_recall_customers(recall_id);

-- Lô đang bị chặn bởi hồ sơ thu hồi còn mở (block_lots): dòng nhập / tồn đầu kỳ khớp (mặt hàng, số lô) hoặc đúng dòng / dòng tồn đầu kỳ đã chụp.
create or replace view lot_recall_blocked as
select distinct r.company_id, r.id as recall_id, r.recall_no, r.recall_date, t.id as lot_line_id, null::int as lot_opening_id, t.item_id
from lot_recalls r
join lot_recall_lots rl on rl.recall_id = r.id and rl.included
join trade_lines t on t.item_id = rl.item_id
     and ((rl.lot_no is not null and t.lot_no = rl.lot_no) or (rl.voucher_id = t.voucher_id and rl.line_no = t.line_no))
join vouchers v on v.id = t.voucher_id and v.company_id = r.company_id and v.voucher_type in ('MH', 'NK', 'TL')
where r.status = 'open' and r.block_lots
union
select distinct r.company_id, r.id, r.recall_no, r.recall_date, null::bigint, o.id, o.item_id
from lot_recalls r
join lot_recall_lots rl on rl.recall_id = r.id and rl.included
join item_openings o on o.company_id = r.company_id and o.item_id = rl.item_id
     and ((rl.lot_no is not null and o.lot_no = rl.lot_no) or rl.opening_id = o.id)
where r.status = 'open' and r.block_lots;
