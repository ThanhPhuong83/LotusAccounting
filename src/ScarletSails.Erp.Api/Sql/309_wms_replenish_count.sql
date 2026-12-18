-- =====================================================================
-- 309_wms_replenish_count: quản lý kho theo việc (WMS) đợt 3 — docs/DE_XUAT_WMS.md.
--   * wms_replenishments: việc bổ sung ô cố định (ô soạn) từ khu cất trữ. Lập tự động khi tồn ô cố định (trừ phần đang chờ soạn, cộng việc bổ sung đang mở)
--     dưới mức tối thiểu — sau mỗi lần lấy hàng ở ô, khi máy / văn phòng xem danh sách — và ngay khi báo thiếu ở ô cố định; số bổ sung = tối đa − tồn dự kiến,
--     lấy ở ô khu cất trữ còn hàng (một việc mỗi ô lấy). Xác nhận chuyển lập phiếu điều chuyển vị trí (chỉ số lượng). reason: min (dưới tối thiểu), short (soạn thiếu).
--   * wms_count_scans: lần quét đếm trên máy cầm tay của biên bản kiểm kê theo vị trí (149) / đếm luân phiên (169): vị trí, mặt hàng, lô, serial, số lượng,
--     người đếm. Số thực tế của dòng biên bản (mặt hàng × vị trí) = tổng các lần quét. wms_count_bins: vị trí đã đếm xong (dòng chưa quét của ô ghi 0).
--     Xử lý chênh lệch vẫn ở màn kiểm kê như hiện nay.
-- =====================================================================

create table wms_replenishments (
    id                 serial primary key,
    company_id         int           not null references companies(id) on delete cascade,
    warehouse_id       int           not null references warehouses(id),
    item_id            int           not null references items(id),
    to_bin_id          int           not null references warehouse_bins(id),
    from_bin_id        int           not null references warehouse_bins(id),
    quantity           numeric(18,3) not null check (quantity > 0),
    reason             varchar(10)   not null check (reason in ('min', 'short')),
    status             varchar(10)   not null default 'open' check (status in ('open', 'done', 'short', 'cancelled')),
    assigned_worker_id int           references shopfloor_workers(id) on delete set null,
    worker_id          int           references shopfloor_workers(id) on delete set null,
    bin_id             int           references warehouse_bins(id),          -- ô thực lấy (khác gợi ý vẫn được)
    lot_no             varchar(60),
    bin_move_id        int           references bin_moves(id) on delete set null,
    created_at         timestamptz   not null default now(),
    done_at            timestamptz,
    note               varchar(300),
    client_id          uuid          unique,
    check (from_bin_id <> to_bin_id)
);
create index ix_wms_repl_wh on wms_replenishments (company_id, warehouse_id, status);
create index ix_wms_repl_to on wms_replenishments (to_bin_id, item_id) where status = 'open';
create index ix_wms_repl_move on wms_replenishments (bin_move_id) where bin_move_id is not null;

create table wms_count_scans (
    id           bigserial primary key,
    company_id   int           not null references companies(id) on delete cascade,
    stocktake_id int           not null references stocktakes(id) on delete cascade,
    bin_id       int           not null references warehouse_bins(id),
    item_id      int           not null references items(id),
    lot_no       varchar(60),
    serial_no    varchar(100),
    quantity     numeric(18,3) not null check (quantity > 0),
    worker_id    int           references shopfloor_workers(id) on delete set null,
    device_id    int           references wms_devices(id) on delete set null,
    scanned_at   timestamptz   not null default now(),
    client_id    uuid          not null unique
);
create index ix_wms_count_scans_st on wms_count_scans (stocktake_id, bin_id, item_id);
create unique index ux_wms_count_scans_serial on wms_count_scans (stocktake_id, item_id, upper(serial_no)) where serial_no is not null;

create table wms_count_bins (
    stocktake_id int           not null references stocktakes(id) on delete cascade,
    bin_id       int           not null references warehouse_bins(id),
    worker_id    int           references shopfloor_workers(id) on delete set null,
    done_at      timestamptz   not null default now(),
    primary key (stocktake_id, bin_id)
);
