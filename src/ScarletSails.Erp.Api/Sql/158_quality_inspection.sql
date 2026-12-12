-- =====================================================================
-- 158_quality_inspection: kiểm tra chất lượng khi nhập kho.
--   items.qc_required: mặt hàng phải kiểm tra khi nhập.
--   company_settings.qc_on_*: loại phiếu nhập phải kiểm (hoá đơn mua, nhập kho từ nhà cung cấp, thành phẩm nhập từ sản xuất,
--     hàng bán bị trả lại); qc_pending_available: hàng chờ kiểm tính vào tồn dùng được khi kiểm khả năng đáp ứng / hoạch định vật tư.
--   qc_plans + qc_plan_criteria: kế hoạch kiểm theo mặt hàng hoặc nhóm hàng — chỉ tiêu định tính (đạt / không đạt) hoặc định lượng
--     (giới hạn dưới / trên, đơn vị đo).
--   qc_inspections: phiếu kiểm tra, một phiếu cho một dòng nhập đã ghi sổ (chứng từ + số dòng — dòng hàng được lập lại khi sửa chứng từ).
--     Chờ kiểm (pending) → kết luận (done): số lượng đạt + không đạt = số lượng nhập.
--   qc_inspection_results: kết quả từng chỉ tiêu (chụp chỉ tiêu của kế hoạch lúc lập phiếu).
--   qc_rejected_serials: serial không đạt (mặt hàng theo dõi serial).
--   qc_dispositions: xử lý hàng không đạt — trả nhà cung cấp (TM), nhận có điều kiện (giảm giá hàng mua CP nếu có), xuất huỷ (XK),
--     chuyển kho hàng lỗi (CK, vẫn khoá). Chứng từ lập ra chỉ huỷ bằng huỷ xử lý.
--   qc_hold_moves: biến động số lượng đang khoá theo (mặt hàng, kho, ngày): chờ kiểm từ ngày nhập đến ngày kết luận; không đạt từ ngày
--     kết luận đến ngày xử lý. Tồn dùng được = tồn − khoá (kiểm tồn âm, tồn lô đích danh, serial).
-- =====================================================================

alter table items add column if not exists qc_required boolean not null default false;

alter table company_settings add column if not exists qc_on_purchase   boolean not null default true;
alter table company_settings add column if not exists qc_on_receipt    boolean not null default true;
alter table company_settings add column if not exists qc_on_production boolean not null default true;
alter table company_settings add column if not exists qc_on_return     boolean not null default true;
alter table company_settings add column if not exists qc_pending_available boolean not null default false;

create table if not exists qc_plans (
    id          serial primary key,
    company_id  int          not null references companies(id) on delete cascade,
    code        varchar(30)  not null,
    name        varchar(200) not null,
    item_id     int references items(id) on delete cascade,
    group_id    int references item_groups(id) on delete cascade,
    sampling    text,
    note        text,
    is_active   boolean      not null default true,
    created_by  int,
    created_at  timestamptz  not null default now(),
    updated_by  int,
    updated_at  timestamptz,
    unique (company_id, code),
    check (num_nonnulls(item_id, group_id) = 1)
);
create unique index if not exists ux_qc_plans_item  on qc_plans (item_id)  where item_id is not null and is_active;
create unique index if not exists ux_qc_plans_group on qc_plans (group_id) where group_id is not null and is_active;

create table if not exists qc_plan_criteria (
    id         serial primary key,
    plan_id    int           not null references qc_plans(id) on delete cascade,
    seq        int           not null,
    name       varchar(200)  not null,
    kind       varchar(8)    not null check (kind in ('check', 'measure')),
    unit       varchar(30),
    min_value  numeric(18,6),
    max_value  numeric(18,6),
    method     text,
    unique (plan_id, seq),
    check (kind = 'measure' or (unit is null and min_value is null and max_value is null)),
    check (kind = 'check' or min_value is not null or max_value is not null),
    check (min_value is null or max_value is null or min_value <= max_value)
);

create table if not exists qc_inspections (
    id             serial primary key,
    company_id     int           not null references companies(id) on delete cascade,
    insp_no        varchar(30)   not null,
    -- null chỉ trong lúc chạy lại tính giá thành (phiếu nhập thành phẩm lập lại) — không khoá hàng.
    voucher_id     bigint references vouchers(id) on delete cascade,
    line_no        int           not null,
    item_id        int           not null references items(id),
    warehouse_id   int           not null references warehouses(id),
    bin_id         int references warehouse_bins(id),
    receipt_date   date          not null,
    quantity       numeric(18,3) not null check (quantity > 0),
    source         varchar(2)    not null check (source in ('MH', 'NK', 'SX', 'TL')),
    partner_id     int references partners(id),
    plan_id        int references qc_plans(id) on delete set null,
    status         varchar(8)    not null default 'pending' check (status in ('pending', 'done')),
    sample_qty     numeric(18,3) check (sample_qty >= 0),
    inspector      varchar(150),
    inspected_date date,
    result_note    text,
    accepted_qty   numeric(18,3),
    rejected_qty   numeric(18,3),
    reject_reason  text,
    decided_date   date,
    decided_by     int,
    decided_at     timestamptz,
    created_at     timestamptz   not null default now(),
    updated_by     int,
    updated_at     timestamptz,
    unique (company_id, insp_no),
    check ((status = 'done') = (decided_date is not null)),
    check (status = 'pending' or (accepted_qty >= 0 and rejected_qty >= 0 and accepted_qty + rejected_qty = quantity)),
    check (decided_date is null or decided_date >= receipt_date)
);
create unique index if not exists ux_qc_inspections_line on qc_inspections (voucher_id, line_no);
create index if not exists ix_qc_inspections_item on qc_inspections (company_id, item_id, warehouse_id);
create index if not exists ix_qc_inspections_status on qc_inspections (company_id, status);

create table if not exists qc_inspection_results (
    inspection_id int           not null references qc_inspections(id) on delete cascade,
    seq           int           not null,
    name          varchar(200)  not null,
    kind          varchar(8)    not null check (kind in ('check', 'measure')),
    unit          varchar(30),
    min_value     numeric(18,6),
    max_value     numeric(18,6),
    method        text,
    measured      numeric(18,6),
    passed        boolean,
    note          text,
    primary key (inspection_id, seq)
);

create table if not exists qc_rejected_serials (
    inspection_id int    not null references qc_inspections(id) on delete cascade,
    serial_id     bigint not null references serials(id),
    primary key (inspection_id, serial_id)
);

create table if not exists qc_dispositions (
    id                serial primary key,
    company_id        int           not null references companies(id) on delete cascade,
    inspection_id     int           not null references qc_inspections(id) on delete restrict,
    kind              varchar(10)   not null check (kind in ('return', 'concession', 'scrap', 'transfer')),
    disp_date         date          not null,
    quantity          numeric(18,3) not null check (quantity > 0),
    from_warehouse_id int           not null references warehouses(id),
    from_bin_id       int references warehouse_bins(id),
    to_warehouse_id   int references warehouses(id),
    to_bin_id         int references warehouse_bins(id),
    account           varchar(20),
    amount            numeric(18,2) not null default 0 check (amount >= 0),
    vat_rate          numeric(5,2),
    voucher_id        bigint references vouchers(id),
    reason            text,
    created_by        int,
    created_at        timestamptz   not null default now(),
    check ((kind = 'transfer') = (to_warehouse_id is not null)),
    check (kind = 'transfer' or to_bin_id is null),
    check ((kind = 'scrap') = (account is not null)),
    check (kind = 'concession' or amount = 0)
);
create index if not exists ix_qc_dispositions_insp on qc_dispositions (inspection_id);
create index if not exists ix_qc_dispositions_voucher on qc_dispositions (voucher_id) where voucher_id is not null;

create table if not exists qc_disposition_serials (
    disposition_id int    not null references qc_dispositions(id) on delete cascade,
    serial_id      bigint not null references serials(id),
    primary key (disposition_id, serial_id)
);

-- Tệp đính kèm phiếu kiểm tra (biên bản kiểm tra, phiếu kết quả của phòng thí nghiệm…).
alter table attachments add column if not exists qc_inspection_id int references qc_inspections(id) on delete cascade;
alter table attachments drop constraint if exists attachments_one_owner;
alter table attachments add constraint attachments_one_owner
    check (num_nonnulls(voucher_id, order_id, asset_id, loan_id, partner_id, cash_request_id, job_id, qc_inspection_id) = 1);
create index if not exists ix_attachments_qc on attachments (qc_inspection_id) where qc_inspection_id is not null;

-- Biến động số lượng khoá: chờ kiểm (pending) và không đạt chưa xử lý (rejected).
create or replace view qc_hold_moves as
    select i.company_id, i.id as inspection_id, i.item_id, i.warehouse_id, i.receipt_date as d, i.quantity as qty, 'pending'::text as stage
    from qc_inspections i where i.voucher_id is not null
    union all
    select i.company_id, i.id, i.item_id, i.warehouse_id, i.decided_date, -i.quantity, 'pending'
    from qc_inspections i where i.voucher_id is not null and i.status = 'done'
    union all
    select i.company_id, i.id, i.item_id, i.warehouse_id, i.decided_date, i.rejected_qty, 'rejected'
    from qc_inspections i where i.voucher_id is not null and i.status = 'done' and i.rejected_qty > 0
    union all
    select i.company_id, i.id, i.item_id, d.from_warehouse_id, d.disp_date, -d.quantity, 'rejected'
    from qc_dispositions d join qc_inspections i on i.id = d.inspection_id where i.voucher_id is not null
    union all
    select i.company_id, i.id, i.item_id, d.to_warehouse_id, d.disp_date, d.quantity, 'rejected'
    from qc_dispositions d join qc_inspections i on i.id = d.inspection_id where i.voucher_id is not null and d.kind = 'transfer';

-- Đánh giá nhà cung cấp (155): tiêu chí thứ năm "kiểm tra khi nhập" — tỷ lệ đạt (theo giá trị nhập) của phiếu kiểm hàng mua kết luận trong kỳ.
alter table supplier_evaluations add column if not exists qc_score numeric(5,1);
alter table supplier_evaluations add column if not exists w_qc int not null default 0;
