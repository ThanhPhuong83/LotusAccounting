-- =====================================================================
-- 305_bad_debt_writeoff_inventory_provision: hai màn riêng người dùng chọn 18/12/2026.
--   1. Xoá nợ phải thu không có khả năng thu hồi (TT 48/2019 Điều 8): mỗi khoản xoá gắn một hoá đơn còn nợ; phiếu kế toán
--      Nợ 2293 (phần bù bằng dự phòng) + Nợ 6426 (phần thiếu) / Có 131; khoản đã xoá theo dõi ngoài bảng tối thiểu 10 năm (track_until);
--      thu hồi được: phiếu thu / báo có Nợ 111/112 / Có 711 (bad_debt_recoveries).
--   2. Dự phòng giảm giá hàng tồn kho (TT 48/2019 Điều 4): mỗi lần lập lưu bảng tổng hợp từng mặt hàng (số lượng, giá gốc,
--      giá trị thuần có thể thực hiện được, mức dự phòng) và phiếu trích thêm Nợ 632 / Có 2294 hoặc hoàn nhập ngược lại.
--   Xoá phiếu (ở màn riêng) xoá luôn bản ghi (on delete cascade).
-- =====================================================================
create table bad_debt_writeoffs (
    id                 serial primary key,
    company_id         int not null references companies(id) on delete cascade,
    voucher_id         bigint not null references vouchers(id) on delete cascade,
    account            varchar(20) not null,
    partner_id         int not null references partners(id),
    invoice_voucher_id bigint references vouchers(id) on delete cascade,
    opening_invoice_id int references opening_invoices(id) on delete cascade,
    doc_no             varchar(120) not null,
    doc_date           date,
    due_date           date,
    write_off_date     date not null,
    amount             numeric(18,2) not null check (amount > 0),
    provision_used     numeric(18,2) not null default 0 check (provision_used >= 0 and provision_used <= amount),
    decision_no        varchar(60),
    decision_date      date,
    reason             text not null,
    track_until        date not null,
    created_by         int references users(id),
    created_at         timestamptz not null default now(),
    check ((invoice_voucher_id is null) <> (opening_invoice_id is null))
);
create index ix_bad_debt_writeoffs_company on bad_debt_writeoffs(company_id, write_off_date);
create index ix_bad_debt_writeoffs_voucher on bad_debt_writeoffs(voucher_id);

create table bad_debt_recoveries (
    id            serial primary key,
    company_id    int not null references companies(id) on delete cascade,
    writeoff_id   int not null references bad_debt_writeoffs(id) on delete cascade,
    voucher_id    bigint not null references vouchers(id) on delete cascade,
    recovery_date date not null,
    amount        numeric(18,2) not null check (amount > 0),
    created_by    int references users(id),
    created_at    timestamptz not null default now()
);
create index ix_bad_debt_recoveries_writeoff on bad_debt_recoveries(writeoff_id);
create index ix_bad_debt_recoveries_voucher on bad_debt_recoveries(voucher_id);

create table inventory_provisions (
    id              serial primary key,
    company_id      int not null references companies(id) on delete cascade,
    provision_date  date not null,
    account         varchar(20) not null,
    expense_account varchar(20) not null,
    required        numeric(18,2) not null,
    existing        numeric(18,2) not null,
    voucher_id      bigint references vouchers(id) on delete cascade,
    note            text,
    created_by      int references users(id),
    created_at      timestamptz not null default now()
);
create index ix_inventory_provisions_company on inventory_provisions(company_id, provision_date);
create index ix_inventory_provisions_voucher on inventory_provisions(voucher_id);

create table inventory_provision_lines (
    id           serial primary key,
    provision_id int not null references inventory_provisions(id) on delete cascade,
    item_id      int not null references items(id),
    quantity     numeric(18,3) not null,
    cost         numeric(18,2) not null,
    nrv_price    numeric(18,2) not null check (nrv_price >= 0),
    provision    numeric(18,2) not null check (provision >= 0),
    basis        text
);
create index ix_inventory_provision_lines_item on inventory_provision_lines(item_id);
