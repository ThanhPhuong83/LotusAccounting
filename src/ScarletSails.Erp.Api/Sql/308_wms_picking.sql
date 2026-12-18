-- =====================================================================
-- 308_wms_picking: quản lý kho theo việc (WMS) đợt 2 — soạn hàng, đóng gói, giao (docs/DE_XUAT_WMS.md, duyệt 18/12/2026).
--   * warehouses.wms_shipping_bin_id: vị trí chờ giao (hàng soạn xong chuyển vào đây, chứng từ xuất lấy từ đây);
--     wms_line_bin_id: vị trí cấp ra chuyền (vật tư soạn cho lệnh sản xuất; trống = vị trí chờ giao);
--     wms_ship_doc: chứng từ lập khi xác nhận giao đơn bán — invoice: hoá đơn bán nháp theo số thực soạn (văn phòng ghi sổ, phát hành hoá đơn điện tử như hiện nay);
--     delivery: phiếu xuất giao hàng (ghi sổ ngay nếu được, hoá đơn lập sau từ phiếu giao).
--   * wms_picks: phiếu soạn theo một nguồn — đơn bán (sale), lệnh điều chuyển giữa nhà máy (transfer), lệnh sản xuất (production, có thể từ lời gọi
--     vật tư của trạm xưởng). open → picked (hết việc soạn) → shipped (đã lập chứng từ xuất) / cancelled.
--   * wms_pick_lines: số cần soạn theo dòng nguồn (dòng đơn bán / mặt hàng của lệnh điều chuyển / vật tư của lệnh sản xuất), lô khách yêu cầu, số giao thiếu.
--   * wms_pick_tasks: việc soạn — lấy ở vị trí nào, lô gợi ý (hạn dùng sớm trước, nhập trước); xác nhận lập phiếu điều chuyển vị trí về vị trí chờ giao.
--   * wms_waves: đợt soạn gom nhiều phiếu soạn cho một lượt đi theo thứ tự đi trong kho.
--   * wms_packages / wms_package_lines: thùng hàng khi đóng gói (nhãn thùng, phiếu đóng gói).
-- =====================================================================

alter table warehouses add column wms_shipping_bin_id int references warehouse_bins(id) on delete set null;
alter table warehouses add column wms_line_bin_id int references warehouse_bins(id) on delete set null;
alter table warehouses add column wms_ship_doc varchar(10) not null default 'invoice' check (wms_ship_doc in ('invoice', 'delivery'));

create table wms_waves (
    id                 serial primary key,
    company_id         int          not null references companies(id) on delete cascade,
    warehouse_id       int          not null references warehouses(id),
    wave_no            varchar(30)  not null,
    note               varchar(300),
    status             varchar(10)  not null default 'open' check (status in ('open', 'done', 'cancelled')),
    assigned_worker_id int          references shopfloor_workers(id) on delete set null,
    created_by         int          not null,
    created_at         timestamptz  not null default now(),
    unique (company_id, wave_no)
);
create index ix_wms_waves_wh on wms_waves (company_id, warehouse_id, status);

create table wms_picks (
    id                  serial primary key,
    company_id          int          not null references companies(id) on delete cascade,
    warehouse_id        int          not null references warehouses(id),
    pick_no             varchar(30)  not null,
    kind                varchar(12)  not null check (kind in ('sale', 'transfer', 'production')),
    order_id            int          references orders(id),
    plant_transfer_id   int          references plant_transfers(id),
    production_order_id int          references production_orders(id),
    andon_id            int          references shopfloor_andon(id) on delete set null,
    wave_id             int          references wms_waves(id) on delete set null,
    staging_bin_id      int          not null references warehouse_bins(id),
    status              varchar(10)  not null default 'open' check (status in ('open', 'picked', 'shipped', 'cancelled')),
    due_date            date,
    note                varchar(300),
    assigned_worker_id  int          references shopfloor_workers(id) on delete set null,
    created_by          int          not null,
    created_at          timestamptz  not null default now(),
    shipped_at          timestamptz,
    voucher_id          bigint       references vouchers(id) on delete set null,
    post_error          text,
    ship_client_id      uuid         unique,
    unique (company_id, pick_no),
    check (num_nonnulls(order_id, plant_transfer_id, production_order_id) = 1),
    check ((kind = 'sale') = (order_id is not null) and (kind = 'transfer') = (plant_transfer_id is not null) and (kind = 'production') = (production_order_id is not null))
);
create index ix_wms_picks_wh on wms_picks (company_id, warehouse_id, status);
create index ix_wms_picks_wave on wms_picks (wave_id);
create index ix_wms_picks_order on wms_picks (order_id) where order_id is not null;
create index ix_wms_picks_transfer on wms_picks (plant_transfer_id) where plant_transfer_id is not null;
create index ix_wms_picks_po on wms_picks (production_order_id) where production_order_id is not null;
create unique index ux_wms_picks_voucher on wms_picks (voucher_id) where voucher_id is not null;

create table wms_pick_lines (
    id             serial primary key,
    pick_id        int           not null references wms_picks(id) on delete cascade,
    line_no        int           not null,
    order_line_id  bigint        references order_lines(id) on delete set null,   -- đơn bán; lệnh điều chuyển / sản xuất theo mặt hàng
    item_id        int           not null references items(id),
    quantity       numeric(18,3) not null check (quantity > 0),
    lot_no         varchar(60),                                                     -- lô khách yêu cầu (chỉ soạn lô này)
    short_qty      numeric(18,3) not null default 0 check (short_qty >= 0),         -- không tìm được hàng: giao thiếu
    unique (pick_id, line_no)
);

create table wms_pick_tasks (
    id                 serial primary key,
    company_id         int           not null references companies(id) on delete cascade,
    warehouse_id       int           not null references warehouses(id),
    pick_id            int           not null references wms_picks(id) on delete cascade,
    pick_line_id       int           not null references wms_pick_lines(id) on delete cascade,
    item_id            int           not null references items(id),
    quantity           numeric(18,3) not null check (quantity > 0),
    from_bin_id        int           references warehouse_bins(id),                -- gợi ý lấy ở đây (null: chưa xếp vị trí / không tìm được ô có hàng)
    suggested_lot      varchar(60),
    suggested_expiry   date,
    status             varchar(10)   not null default 'open' check (status in ('open', 'done', 'short', 'cancelled')),
    bin_id             int           references warehouse_bins(id),                -- thực lấy ở đây
    lot_no             varchar(60),
    expiry_date        date,
    serials            text[],
    worker_id          int           references shopfloor_workers(id) on delete set null,
    bin_move_id        int           references bin_moves(id) on delete set null,
    created_at         timestamptz   not null default now(),
    done_at            timestamptz,
    note               varchar(300),
    from_short_id      int           references wms_pick_tasks(id) on delete set null,   -- lập lại từ lần báo thiếu của việc này
    client_id          uuid          unique
);
create index ix_wms_pick_tasks_pick on wms_pick_tasks (pick_id);
create index ix_wms_pick_tasks_wh on wms_pick_tasks (company_id, warehouse_id, status);

create table wms_packages (
    id          serial primary key,
    pick_id     int           not null references wms_picks(id) on delete cascade,
    package_no  int           not null,
    weight      numeric(12,3) check (weight > 0),
    created_at  timestamptz   not null default now(),
    client_id   uuid          not null unique,
    unique (pick_id, package_no)
);

create table wms_package_lines (
    id          serial primary key,
    package_id  int           not null references wms_packages(id) on delete cascade,
    item_id     int           not null references items(id),
    lot_no      varchar(60),
    quantity    numeric(18,3) not null check (quantity > 0),
    worker_id   int           references shopfloor_workers(id) on delete set null,
    created_at  timestamptz   not null default now(),
    client_id   uuid          not null unique
);
create index ix_wms_package_lines_package on wms_package_lines (package_id);
