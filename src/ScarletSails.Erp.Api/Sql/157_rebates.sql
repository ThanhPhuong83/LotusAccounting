-- 157: chiết khấu thương mại theo doanh số (thoả thuận bậc thang với khách hàng / nhà cung cấp).
-- Căn cứ: Điều 19 Nghị định 123/2020/NĐ-CP sửa đổi bởi Nghị định 70/2025/NĐ-CP (hiệu lực 01/06/2025) — chiết khấu căn cứ số lượng, doanh số: điều chỉnh
-- trên hoá đơn của lần mua cuối cùng hoặc kỳ tiếp sau (số chiết khấu không vượt giá trị hàng hoá, dịch vụ ghi trên hoá đơn đó), hoặc lập hoá đơn điều
-- chỉnh kèm bảng kê các số hoá đơn cần điều chỉnh, số tiền, tiền thuế điều chỉnh (bảng kê lưu tại đơn vị).
-- Bên bán: quyết toán thành chứng từ giảm giá hàng bán (TL chỉ giảm giá) ghi Nợ TK chiết khấu thương mại do đơn vị chọn (vouchers.allowance_account);
-- cách "trừ trên hoá đơn kỳ sau" gắn chứng từ đó vào hoá đơn bán (vouchers.rebate_invoice_id) — hoá đơn điện tử thể hiện dòng chiết khấu thương mại.
-- Bên mua: quyết toán thành chứng từ giảm giá hàng mua (CP chỉ giảm giá) theo các dòng hoá đơn mua trong bảng kê (giảm giá trị kho / giá vốn phần đã bán).
-- Trích trước (bên bán, tuỳ chọn đơn vị): bước cuối kỳ "rebate-accrual" ghi Nợ / Có hai TK do đơn vị chọn theo doanh số đã đạt × bậc đang đạt; quyết
-- toán hoàn nhập phần đã trích của kỳ thoả thuận.

alter table company_settings add column if not exists rebate_sale_account varchar(20);
alter table company_settings add column if not exists rebate_accrual_debit varchar(20);
alter table company_settings add column if not exists rebate_accrual_credit varchar(20);
-- Điền sẵn TK chiết khấu thương mại bên bán khi hệ thống TK của đơn vị đang có TK 5211 (đơn vị đổi được ở Tuỳ chọn đơn vị).
update company_settings s set rebate_sale_account = '5211'
where s.rebate_sale_account is null and exists (select 1 from accounts a where a.company_id = s.company_id and a.code = '5211');

create table if not exists rebate_agreements (
    id               serial primary key,
    company_id       int           not null references companies(id) on delete cascade,
    code             varchar(30)   not null,
    name             varchar(200)  not null,
    side             varchar(10)   not null check (side in ('sale', 'purchase')),
    partner_id       int           not null references partners(id),
    contract_id      int references contracts(id) on delete set null,
    valid_from       date          not null,
    valid_to         date          not null,
    -- Kỳ quyết toán trong thời hạn thoả thuận: tháng / quý / nửa năm / năm (theo lịch, cắt theo thời hạn) hoặc cả thời hạn.
    settle_period    varchar(10)   not null check (settle_period in ('month', 'quarter', 'half', 'year', 'whole')),
    -- Căn cứ: doanh số (giá trị chưa thuế sau chiết khấu trên hoá đơn, quy VND) hoặc số lượng (đơn vị cơ bản).
    basis            varchar(10)   not null check (basis in ('amount', 'quantity')),
    -- Trừ hàng trả lại / giảm giá (không gồm chứng từ do quyết toán chiết khấu lập) trong kỳ khỏi căn cứ.
    deduct_returns   boolean       not null default true,
    -- all: đạt bậc nào áp mức của bậc đó cho toàn bộ căn cứ; step: luỹ tiến từng phần (phần căn cứ trong khoảng bậc nào áp mức bậc đó).
    tier_method      varchar(10)   not null check (tier_method in ('all', 'step')),
    -- Mức của bậc: percent = % căn cứ doanh số; per_unit = số tiền / đơn vị (căn cứ số lượng); lump = số tiền cố định khi đạt bậc (chỉ với all).
    value_type       varchar(10)   not null check (value_type in ('percent', 'per_unit', 'lump')),
    status           varchar(10)   not null default 'draft' check (status in ('draft', 'active', 'closed')),
    note             varchar(1000),
    created_by       int references users(id) on delete set null,
    created_at       timestamptz   not null default now(),
    updated_by       int references users(id) on delete set null,
    updated_at       timestamptz,
    approved_by      int references users(id) on delete set null,
    approved_at      timestamptz,
    unique (company_id, code),
    check (valid_to >= valid_from),
    check (value_type <> 'per_unit' or basis = 'quantity'),
    check (value_type <> 'lump' or tier_method = 'all')
);
create index if not exists ix_rebate_agreements_partner on rebate_agreements (company_id, partner_id);

-- Phạm vi hàng: không có dòng = mọi hàng hoá, dịch vụ (bên mua: mọi hàng tồn kho). Mỗi dòng một mặt hàng hoặc một nhóm hàng.
create table if not exists rebate_agreement_items (
    id            serial primary key,
    agreement_id  int not null references rebate_agreements(id) on delete cascade,
    item_id       int references items(id),
    item_group_id int references item_groups(id),
    check ((item_id is null) <> (item_group_id is null))
);
create index if not exists ix_rebate_agreement_items on rebate_agreement_items (agreement_id);

create table if not exists rebate_tiers (
    id            serial primary key,
    agreement_id  int           not null references rebate_agreements(id) on delete cascade,
    threshold     numeric(18,3) not null check (threshold >= 0),
    value         numeric(18,4) not null check (value >= 0),
    unique (agreement_id, threshold)
);

create table if not exists rebate_settlements (
    id               serial primary key,
    company_id       int           not null references companies(id) on delete cascade,
    agreement_id     int           not null references rebate_agreements(id),
    period_from      date          not null,
    period_to        date          not null,
    -- adjust = hoá đơn điều chỉnh kèm bảng kê; next_invoice = trừ trên hoá đơn bán của lần mua cuối / kỳ sau (bên bán);
    -- none = chốt kỳ không có chiết khấu (chưa đạt bậc) — lưu căn cứ để đối chiếu, không lập chứng từ.
    method           varchar(15)   not null check (method in ('adjust', 'next_invoice', 'none')),
    settle_date      date          not null,
    basis_amount     numeric(18,2) not null,
    basis_qty        numeric(18,3) not null,
    tier_threshold   numeric(18,3),
    rebate_amount    numeric(18,2) not null check (rebate_amount >= 0),
    check ((method = 'none') = (rebate_amount = 0)),
    vat_amount       numeric(18,2) not null,
    accrual_reversed numeric(18,2) not null default 0,
    reversal_voucher_id bigint references vouchers(id) on delete set null,
    invoice_voucher_id  bigint references vouchers(id),
    note             varchar(500),
    created_by       int references users(id) on delete set null,
    created_at       timestamptz   not null default now(),
    unique (agreement_id, period_from)
);

-- Chứng từ chiết khấu do quyết toán lập (TL / CP chỉ giảm giá; bên mua có thể nhiều chứng từ — mỗi thuế suất một chứng từ).
alter table vouchers add column if not exists rebate_settlement_id int references rebate_settlements(id) on delete set null;
-- Giảm giá hàng bán ghi Nợ TK này thay cho 5213 (chiết khấu thương mại theo tuỳ chọn đơn vị lúc quyết toán).
alter table vouchers add column if not exists allowance_account varchar(20);
-- Chứng từ chiết khấu trừ trên hoá đơn bán này (cách "trừ trên hoá đơn kỳ sau").
alter table vouchers add column if not exists rebate_invoice_id bigint references vouchers(id);
create index if not exists ix_vouchers_rebate_settlement on vouchers (rebate_settlement_id) where rebate_settlement_id is not null;
create index if not exists ix_vouchers_rebate_invoice on vouchers (rebate_invoice_id) where rebate_invoice_id is not null;

-- Bảng kê: từng dòng hoá đơn được chiết khấu — số hoá đơn, căn cứ, số chiết khấu, thuế điều chỉnh.
create table if not exists rebate_settlement_lines (
    id             bigserial primary key,
    settlement_id  int           not null references rebate_settlements(id) on delete cascade,
    voucher_id     bigint        not null references vouchers(id),
    trade_line_id  bigint        not null references trade_lines(id),
    item_id        int           not null references items(id),
    basis_amount   numeric(18,2) not null,
    basis_qty      numeric(18,3) not null,
    rebate_amount  numeric(18,2) not null,
    vat_rate       numeric(5,2),
    vat_amount     numeric(18,2) not null
);
create index if not exists ix_rebate_settlement_lines on rebate_settlement_lines (settlement_id);

-- Trích trước từng tháng (bước cuối kỳ): số trích thêm (âm = giảm) của thoả thuận × kỳ quyết toán; xoá theo chứng từ khi chạy lại / huỷ bước.
create table if not exists rebate_accrual_lines (
    id            bigserial primary key,
    company_id    int           not null references companies(id) on delete cascade,
    agreement_id  int           not null references rebate_agreements(id),
    period_from   date          not null,
    year          int           not null,
    month         int           not null check (month between 1 and 12),
    estimate      numeric(18,2) not null,
    amount        numeric(18,2) not null,
    debit_account  varchar(20)  not null,
    credit_account varchar(20)  not null,
    voucher_id    bigint        not null references vouchers(id) on delete cascade
);
create index if not exists ix_rebate_accrual_lines on rebate_accrual_lines (agreement_id, period_from);
