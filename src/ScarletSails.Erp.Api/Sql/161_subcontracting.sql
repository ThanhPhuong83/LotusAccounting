-- =====================================================================
-- 161_subcontracting: gia công ngoài (thuê bên ngoài gia công).
--   * Kho tại bên gia công: kho thường đánh dấu is_subcontract, gắn đối tượng = bên nhận gia công; TK kho do đơn vị chọn (để trống = TK kho của
--     mặt hàng như 152, hoặc TK kho riêng đầu 15 như 154 — theo quy tắc TK kho riêng 113). Hàng ở kho này là tồn kho thật: lên báo cáo tồn, đối chiếu
--     với bên gia công.
--   * Lệnh gia công GCyyMM-nnnn: bên gia công, kho tại bên gia công, kho nhận thành phẩm, mặt hàng dịch vụ phí gia công, TK tập hợp (mặc định theo tuỳ
--     chọn đơn vị, 154), vụ việc; dòng thành phẩm (SL đặt, đơn giá phí gia công) + định mức NVL chụp từ định mức mặt hàng lúc lập (sửa được).
--   * Giao NVL / nhận lại NVL: phiếu chuyển kho (CK) gắn lệnh — kho của đơn vị ↔ kho tại bên gia công.
--   * Lần nhận thành phẩm: tiêu hao NVL = định mức × SL nhận (sửa theo báo cáo quyết toán của bên gia công) → phiếu xuất kho từ kho tại bên gia công
--     Nợ TK tập hợp; phí gia công → hoá đơn mua dịch vụ chưa nhận hoá đơn (117) Nợ TK tập hợp / Có 331 chưa thuế (thuế ghi khi nhận hoá đơn);
--     chi phí khác của lần nhận → phiếu kế toán Nợ TK tập hợp / Có TK đối ứng; phiếu nhập kho thành phẩm Có TK tập hợp = NVL + phí + chi phí khác
--     (tính giá xuất kho cuối tháng đồng bộ lại như lắp ráp).
--   * Quyết toán lệnh: NVL còn ở bên gia công của lệnh = giao − nhận lại − tiêu hao; từng phần xử lý: nhận lại kho (CK), bắt bồi thường (XK Nợ TK
--     phải thu bồi thường theo tuỳ chọn đơn vị, mặc định 1388, đối tượng = bên gia công) hoặc tính vào giá thành (XK Nợ TK tập hợp + chứng từ chi phí
--     mua hàng CP cộng vào giá trị các dòng nhập thành phẩm của lệnh). Quyết toán xong lệnh đóng; huỷ quyết toán xoá chứng từ, mở lại lệnh.
-- =====================================================================

alter table company_settings add column if not exists subcontract_wip_account varchar(20) not null default '154';
alter table company_settings add column if not exists subcontract_claim_account varchar(20) not null default '1388';

alter table warehouses add column if not exists is_subcontract boolean not null default false;

create table if not exists subcontract_orders (
    id                    serial primary key,
    company_id            int          not null references companies(id) on delete cascade,
    order_no              varchar(30)  not null,
    order_date            date         not null,
    due_date              date,
    partner_id            int          not null references partners(id),
    warehouse_id          int          not null references warehouses(id),
    finished_warehouse_id int          not null references warehouses(id),
    fee_item_id           int          references items(id),
    wip_account           varchar(20)  not null,
    job_id                int          references jobs(id),
    description           text,
    status                varchar(12)  not null default 'open' check (status in ('open', 'closed', 'cancelled')),
    cancel_reason         text,
    created_by            int,
    created_at            timestamptz  not null default now(),
    unique (company_id, order_no)
);
create index if not exists ix_subcontract_orders_company on subcontract_orders(company_id, status, order_date);

create table if not exists subcontract_order_lines (
    id         serial primary key,
    order_id   int           not null references subcontract_orders(id) on delete cascade,
    line_no    int           not null,
    item_id    int           not null references items(id),
    quantity   numeric(18,3) not null check (quantity > 0),
    fee_price  numeric(18,2) not null default 0 check (fee_price >= 0),
    note       text,
    unique (order_id, line_no)
);

-- Định mức NVL cho một đơn vị thành phẩm của dòng (đã gồm hao hụt).
create table if not exists subcontract_order_materials (
    id          serial primary key,
    line_id     int           not null references subcontract_order_lines(id) on delete cascade,
    line_no     int           not null,
    material_id int           not null references items(id),
    per_unit    numeric(18,6) not null check (per_unit > 0),
    unique (line_id, material_id)
);

-- Giao NVL (out: kho đơn vị → kho tại bên gia công) / nhận lại NVL (back: ngược lại) — một phiếu chuyển kho mỗi lần.
create table if not exists subcontract_transfers (
    id            serial primary key,
    order_id      int          not null references subcontract_orders(id),
    direction     varchar(4)   not null check (direction in ('out', 'back')),
    transfer_date date         not null,
    voucher_id    bigint       references vouchers(id) on delete set null,
    note          text,
    created_by    int,
    created_at    timestamptz  not null default now()
);
create index if not exists ix_subcontract_transfers_order on subcontract_transfers(order_id);

create table if not exists subcontract_receipts (
    id             serial primary key,
    order_id       int          not null references subcontract_orders(id),
    receipt_no     int          not null,
    receipt_date   date         not null,
    warehouse_id   int          not null references warehouses(id),
    note           text,
    out_voucher_id bigint       references vouchers(id) on delete set null,
    in_voucher_id  bigint       references vouchers(id) on delete set null,
    fee_voucher_id bigint       references vouchers(id) on delete set null,
    cost_voucher_id bigint      references vouchers(id) on delete set null,
    created_by     int,
    created_at     timestamptz  not null default now(),
    unique (order_id, receipt_no)
);

-- Dòng thành phẩm nhận (line_no = số dòng trên phiếu nhập kho, = số dòng trên hoá đơn phí gia công nếu có phí).
create table if not exists subcontract_receipt_lines (
    id            serial primary key,
    receipt_id    int           not null references subcontract_receipts(id) on delete cascade,
    line_no       int           not null,
    order_line_id int           not null references subcontract_order_lines(id),
    quantity      numeric(18,3) not null check (quantity > 0),
    fee_amount    numeric(18,0) not null default 0 check (fee_amount >= 0),
    lot_no        varchar(50),
    expiry_date   date,
    serials       varchar(100)[],
    bin_id        int           references warehouse_bins(id),
    unique (receipt_id, line_no)
);

-- NVL tiêu hao của dòng thành phẩm (line_no = số dòng trên phiếu xuất kho; hàng theo lô đã tách theo lô).
create table if not exists subcontract_receipt_materials (
    id                serial primary key,
    receipt_line_id   int           not null references subcontract_receipt_lines(id) on delete cascade,
    line_no           int           not null,
    material_id       int           not null references items(id),
    quantity          numeric(18,3) not null check (quantity > 0),
    source_line_id    bigint,
    source_opening_id int,
    serials           varchar(100)[]
);

create table if not exists subcontract_receipt_costs (
    id          serial primary key,
    receipt_id  int           not null references subcontract_receipts(id) on delete cascade,
    line_no     int           not null,
    description varchar(500),
    account     varchar(20)   not null,
    partner_id  int           references partners(id),
    amount      numeric(18,0) not null check (amount > 0)
);

create table if not exists subcontract_settlements (
    id                  serial primary key,
    order_id            int          not null unique references subcontract_orders(id),
    settle_date         date         not null,
    note                text,
    return_warehouse_id int          references warehouses(id),
    return_voucher_id   bigint       references vouchers(id) on delete set null,
    claim_voucher_id    bigint       references vouchers(id) on delete set null,
    out_voucher_id      bigint       references vouchers(id) on delete set null,
    cost_voucher_id     bigint       references vouchers(id) on delete set null,
    claim_account       varchar(20),
    created_by          int,
    created_at          timestamptz  not null default now()
);

create table if not exists subcontract_settlement_lines (
    id            serial primary key,
    settlement_id int           not null references subcontract_settlements(id) on delete cascade,
    material_id   int           not null references items(id),
    treatment     varchar(8)    not null check (treatment in ('return', 'claim', 'cost')),
    quantity      numeric(18,3) not null check (quantity > 0)
);

-- Mọi chứng từ do gia công ngoài lập gắn lệnh: khoá sửa / xoá ngoài màn Gia công ngoài, loại khỏi tập hợp chi phí tính giá thành tháng.
alter table vouchers add column if not exists subcontract_order_id int references subcontract_orders(id) on delete set null;
create index if not exists ix_vouchers_subcontract_order on vouchers(subcontract_order_id) where subcontract_order_id is not null;
