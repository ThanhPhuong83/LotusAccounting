-- =====================================================================
-- 307_wms: quản lý kho theo việc (WMS) đợt 1 — docs/DE_XUAT_WMS.md (duyệt 18/12/2026). Phân hệ "wms", bật cho từng kho.
--   * warehouses.wms: kho quản lý theo việc; wms_receiving_bin_id: vị trí nhận hàng (hàng nhận bằng máy cầm tay nhập vào đây, chờ cất);
--     wms_putaway_rules: thứ tự quy tắc gợi ý vị trí cất — fixed (ô cố định), same (ô đang chứa cùng mặt hàng còn chỗ), empty (ô trống).
--   * wms_zones: khu trong kho (nhận hàng, cất trữ, soạn lẻ, chờ kiểm, giao hàng, hàng hỏng). warehouse_bins.zone_id, walk_seq (thứ tự đi).
--   * wms_fixed_bins: ô cố định của mặt hàng trong kho (một ô), mức tối thiểu / tối đa (dùng ở đợt 3).
--   * wms_devices: máy cầm tay gắn một kho, xác thực bằng mã máy (chỉ lưu bản băm) như trạm xưởng; wms_logins: nhân viên kho đăng nhập máy
--     (danh mục công nhân dùng chung với điều hành xưởng — shopfloor_workers).
--   * wms_receipts / wms_receipt_lines: phiếu nhận hàng theo đơn mua trên máy cầm tay; xong thì lập hoá đơn mua (voucher_id) — VND: hàng về
--     trước hoá đơn về sau (117), ghi sổ ngay nếu được; ngoại tệ hoặc không ghi sổ được: để nháp, post_error ghi lý do để văn phòng xử lý.
--   * wms_tasks: việc kho (đợt 1: cất hàng). Lập theo chứng từ nhận đã ghi sổ (mặt hàng phải kiểm: chờ kiểm đạt); xác nhận cất lập phiếu điều chuyển
--     vị trí (bin_moves — chỉ số lượng, không ghi sổ cái). Mọi thao tác máy có client_id để gửi lại khi mất mạng mà không ghi trùng.
-- =====================================================================

alter table warehouses add column wms boolean not null default false;
alter table warehouses add column wms_receiving_bin_id int references warehouse_bins(id) on delete set null;
alter table warehouses add column wms_putaway_rules varchar(40) not null default 'fixed,same,empty';

create table wms_zones (
    id           serial primary key,
    company_id   int          not null references companies(id) on delete cascade,
    warehouse_id int          not null references warehouses(id) on delete cascade,
    code         varchar(30)  not null,
    name         varchar(150) not null,
    kind         varchar(10)  not null check (kind in ('receiving', 'storage', 'picking', 'qc', 'shipping', 'damaged')),
    unique (warehouse_id, code)
);

alter table warehouse_bins add column zone_id int references wms_zones(id) on delete set null;
alter table warehouse_bins add column walk_seq int;

create table wms_fixed_bins (
    id           serial primary key,
    company_id   int           not null references companies(id) on delete cascade,
    warehouse_id int           not null references warehouses(id) on delete cascade,
    item_id      int           not null references items(id) on delete cascade,
    bin_id       int           not null references warehouse_bins(id) on delete cascade,
    min_qty      numeric(18,3) check (min_qty >= 0),
    max_qty      numeric(18,3) check (max_qty > 0),
    unique (warehouse_id, item_id),
    check (min_qty is null or max_qty is null or min_qty <= max_qty)
);

create table wms_devices (
    id           serial primary key,
    company_id   int          not null references companies(id) on delete cascade,
    warehouse_id int          not null references warehouses(id),
    code         varchar(30)  not null,
    name         varchar(150) not null,
    token_hash   varchar(64)  not null unique,
    token_hint   varchar(8)   not null,
    is_active    boolean      not null default true,
    last_seen    timestamptz,
    created_by   int          not null,
    unique (company_id, code)
);

create table wms_logins (
    id         serial primary key,
    device_id  int          not null references wms_devices(id) on delete cascade,
    worker_id  int          not null references shopfloor_workers(id) on delete cascade,
    login_at   timestamptz  not null default now(),
    logout_at  timestamptz
);
create unique index ux_wms_logins_open_device on wms_logins (device_id) where logout_at is null;
create unique index ux_wms_logins_open_worker on wms_logins (worker_id) where logout_at is null;

create table wms_receipts (
    id           serial primary key,
    company_id   int          not null references companies(id) on delete cascade,
    warehouse_id int          not null references warehouses(id),
    receipt_no   varchar(30)  not null,
    order_id     int          not null references orders(id),
    device_id    int          references wms_devices(id) on delete set null,
    worker_id    int          references shopfloor_workers(id) on delete set null,
    receiving_bin_id int      not null references warehouse_bins(id),   -- vị trí nhận hàng lúc lập phiếu (dòng hoá đơn mua ghi vào đây)
    status       varchar(10)  not null default 'open' check (status in ('open', 'done', 'cancelled')),
    started_at   timestamptz  not null default now(),
    done_at      timestamptz,
    voucher_id   bigint       references vouchers(id) on delete set null,
    post_error   text,
    client_id    uuid         not null unique,
    unique (company_id, receipt_no)
);
create index ix_wms_receipts_wh on wms_receipts (company_id, warehouse_id, status);
create unique index ux_wms_receipts_open on wms_receipts (order_id, warehouse_id) where status = 'open';

create table wms_receipt_lines (
    id           serial primary key,
    receipt_id   int           not null references wms_receipts(id) on delete cascade,
    item_id      int           not null references items(id),
    quantity     numeric(18,3) not null check (quantity > 0),   -- theo đơn vị cơ bản
    uom          varchar(30),                                    -- đơn vị quét / nhập (null = cơ bản)
    uom_qty      numeric(18,3),
    lot_no       varchar(60),
    expiry_date  date,
    serials      text[],
    worker_id    int           references shopfloor_workers(id) on delete set null,
    scanned_at   timestamptz   not null default now(),
    client_id    uuid          not null unique
);
create index ix_wms_receipt_lines_receipt on wms_receipt_lines (receipt_id);

create table wms_tasks (
    id                serial primary key,
    company_id        int           not null references companies(id) on delete cascade,
    warehouse_id      int           not null references warehouses(id),
    kind              varchar(10)   not null default 'putaway' check (kind in ('putaway')),
    status            varchar(10)   not null check (status in ('waiting_qc', 'open', 'done', 'cancelled')),
    receipt_id        int           references wms_receipts(id) on delete cascade,
    item_id           int           not null references items(id),
    quantity          numeric(18,3) not null check (quantity > 0),
    from_bin_id       int           references warehouse_bins(id),
    suggested_bin_id  int           references warehouse_bins(id) on delete set null,
    bin_id            int           references warehouse_bins(id),
    assigned_worker_id int          references shopfloor_workers(id) on delete set null,
    worker_id         int           references shopfloor_workers(id) on delete set null,
    bin_move_id       int           references bin_moves(id) on delete set null,
    created_at        timestamptz   not null default now(),
    done_at           timestamptz,
    note              varchar(300),
    client_id         uuid          unique
);
create index ix_wms_tasks_wh on wms_tasks (company_id, warehouse_id, status);
create index ix_wms_tasks_receipt on wms_tasks (receipt_id);
