-- =====================================================================
-- 144_serials: số serial và bảo hành.
--   items.track_serial: mặt hàng theo dõi serial — dòng nhập / xuất / chuyển kho / trả lại đã ghi sổ phải ghi đủ serial (số serial = số lượng).
--   items.warranty_months: thời hạn bảo hành mặc định (tháng) tính từ ngày bán.
--   serials: số serial theo mặt hàng. trade_line_serials: serial trên dòng chứng từ hàng (xoá dòng xoá theo); warranty_months chụp lúc bán.
--   opening_serials: serial của tồn kho đầu kỳ.
--   Tình trạng serial không lưu: tính từ chuỗi nhập / xuất / chuyển của chứng từ đã ghi sổ (kiểm tra khi lưu, ghi sổ, bỏ ghi sổ, xoá).
--   warranty_claims: phiếu tiếp nhận bảo hành theo serial.
-- =====================================================================

alter table items add column if not exists track_serial boolean not null default false;
alter table items add column if not exists warranty_months int not null default 0 check (warranty_months between 0 and 240);

create table if not exists serials (
    id          bigserial primary key,
    company_id  int          not null references companies(id) on delete cascade,
    item_id     int          not null references items(id) on delete cascade,
    serial_no   varchar(60)  not null,
    note        text,
    created_at  timestamptz  not null default now(),
    unique (company_id, item_id, serial_no)
);
create index if not exists ix_serials_no on serials (company_id, serial_no);

create table if not exists trade_line_serials (
    trade_line_id   bigint not null references trade_lines(id) on delete cascade,
    serial_id       bigint not null references serials(id),
    warranty_months int,
    primary key (trade_line_id, serial_id)
);
create index if not exists ix_trade_line_serials_serial on trade_line_serials (serial_id);

create table if not exists opening_serials (
    opening_id  int    not null references item_openings(id) on delete cascade,
    serial_id   bigint not null references serials(id),
    primary key (opening_id, serial_id)
);
create index if not exists ix_opening_serials_serial on opening_serials (serial_id);

create table if not exists warranty_claims (
    id             serial primary key,
    company_id     int           not null references companies(id) on delete cascade,
    claim_no       varchar(30)   not null,
    received_date  date          not null,
    serial_id      bigint        not null references serials(id),
    partner_id     int references partners(id),
    contact        text,
    issue          text          not null,
    status         varchar(12)   not null default 'received' check (status in ('received', 'repairing', 'done', 'returned', 'rejected')),
    in_warranty    boolean       not null default false,
    warranty_until date,
    resolution     text,
    returned_date  date,
    cost           numeric(18,2) not null default 0 check (cost >= 0),
    note           text,
    created_by     int,
    created_at     timestamptz   not null default now(),
    updated_by     int,
    updated_at     timestamptz,
    unique (company_id, claim_no)
);
create index if not exists ix_warranty_claims_serial on warranty_claims (serial_id);
