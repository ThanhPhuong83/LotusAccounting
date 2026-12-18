-- =====================================================================
-- 313_dms_van_sales: bán hàng hiện trường đợt 3 — bán trên xe.
-- Xe bán hàng là một kho (kho xe) giao cho một nhân viên (tài khoản điện thoại); hàng lên xe bằng phiếu chuyển kho từ kho nguồn (phiếu xuất kho kiêm vận chuyển
-- nội bộ điện tử lập từ phiếu chuyển kho như hiện có). Bán tại điểm bán: đơn bán (như đặt hàng) + hoá đơn bán ghi sổ từ đơn, xuất từ kho xe (lô tự chọn hạn dùng sớm
-- trước); ký hiệu hoá đơn điện tử của xe (nếu khai) thì phát hành ngay. Cuối ngày quyết toán xe: nhân viên đếm hàng còn trên xe, tiền đang giữ → văn phòng xác nhận:
-- phiếu chuyển kho trả hàng về kho nguồn, chênh lệch → biên bản kiểm kê kho xe (xử lý ở màn Kiểm kê như hiện có).
-- =====================================================================

create table dms_vans (
    id                 serial primary key,
    company_id         int          not null references companies(id) on delete cascade,
    code               varchar(30)  not null,
    name               varchar(200) not null,
    plate_no           varchar(20),
    warehouse_id       int          not null references warehouses(id),
    home_warehouse_id  int          not null references warehouses(id),
    user_id            int references users(id),
    einvoice_series_id int references einvoice_series(id),
    note               varchar(500),
    is_active          boolean      not null default true,
    created_at         timestamptz  not null default now(),
    unique (company_id, code),
    unique (warehouse_id),
    check (warehouse_id <> home_warehouse_id)
);
-- Một nhân viên giữ tối đa một xe đang dùng.
create unique index ux_dms_vans_user on dms_vans (user_id) where is_active and user_id is not null;

-- Lần ghé bán trên xe: đơn (order_id như đặt hàng) + hoá đơn bán; lỗi phát hành hoá đơn điện tử để văn phòng phát hành lại.
alter table dms_visits
    add column van_id         int references dms_vans(id),
    add column invoice_id     bigint references vouchers(id) on delete set null,
    add column einvoice_error varchar(500);

create table dms_van_settlements (
    id                serial primary key,
    company_id        int           not null references companies(id) on delete cascade,
    van_id            int           not null references dms_vans(id),
    settle_date       date          not null,
    user_id           int references users(id),
    status            varchar(10)   not null default 'submitted' check (status in ('submitted', 'done')),
    cash_counted      numeric(18,2) not null default 0 check (cash_counted >= 0),
    note              varchar(500),
    return_voucher_id bigint references vouchers(id) on delete set null,
    stocktake_id      int references stocktakes(id) on delete set null,
    submitted_at      timestamptz   not null default now(),
    done_by           int references users(id),
    done_at           timestamptz,
    unique (van_id, settle_date)
);

create table dms_van_settlement_lines (
    settlement_id int           not null references dms_van_settlements(id) on delete cascade,
    item_id       int           not null references items(id),
    system_qty    numeric(18,3) not null,
    counted_qty   numeric(18,3) not null check (counted_qty >= 0),
    return_qty    numeric(18,3) not null default 0 check (return_qty >= 0),
    primary key (settlement_id, item_id)
);
