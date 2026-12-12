-- 168: hợp đồng xây dựng ghi nhận doanh thu, chi phí theo phần công việc hoàn thành (Chuẩn mực kế toán số 15 — QĐ 165/2002/QĐ-BTC;
-- TK 337 "Thanh toán theo tiến độ hợp đồng xây dựng" theo TT 99/2025/TT-BTC, theo dõi chi tiết từng hợp đồng).
--   * Hợp đồng xây dựng = hợp đồng bán (109) + vụ việc tập hợp chi phí; cách thanh toán: theo tiến độ kế hoạch (doanh thu Nợ 337 / Có 511 theo phần
--     hoàn thành nhà thầu tự xác định, hoá đơn Nợ 131 / Có 337) hoặc theo giá trị khối lượng khách hàng xác nhận (doanh thu theo hoá đơn — đoạn 22 VAS 15).
--   * Phương pháp xác định phần hoàn thành (đoạn 30): chi phí đã phát sinh / tổng dự toán, đánh giá phần công việc, khối lượng hoàn thành / tổng khối lượng.
--   * Dự toán (doanh thu, chi phí) theo lần điều chỉnh có hiệu lực; khoản thay đổi / thưởng / khoản thanh toán khác chỉ tính khi đủ điều kiện (đoạn 13–15).
--   * Kỳ ghi nhận: luỹ kế từ khởi công (đoạn 36), chênh lệch với kỳ trước lập thành phiếu kế toán; không ước tính đáng tin cậy → doanh thu = chi phí
--     có khả năng thu hồi, không ghi lợi nhuận (đoạn 32–33).

-- ---------- TK 337 (lưỡng tính, theo dõi theo đối tượng) ----------
insert into account_templates (template, code, name, parent_code, nature, track_partner)
select 'VN', '337', 'Thanh toán theo tiến độ hợp đồng xây dựng', null, 'B', true
where not exists (select 1 from account_templates where template = 'VN' and code = '337');

insert into accounts (company_id, code, name, parent_code, level, nature, track_partner)
select c.id, '337', 'Thanh toán theo tiến độ hợp đồng xây dựng', null, 1, 'B', true
from companies c
where not exists (select 1 from accounts a where a.company_id = c.id and a.code = '337');

-- ---------- Hợp đồng xây dựng ----------
create table if not exists construction_contracts (
    id                  serial primary key,
    company_id          int           not null references companies(id) on delete cascade,
    contract_id         int           not null unique references contracts(id) on delete cascade,
    job_id              int           not null references jobs(id),
    billing_method      varchar(10)   not null check (billing_method in ('plan', 'volume')),
    progress_method     varchar(10)   not null check (progress_method in ('cost', 'survey', 'physical')),
    revenue_account     varchar(20)   not null,
    billing_account     varchar(20)   not null default '337',
    wip_account         varchar(20)   not null default '154',
    cost_account        varchar(20)   not null default '632',
    -- TK chi phí trực tiếp chưa kết chuyển (cộng vào chi phí đã phát sinh; phải kết chuyển hết vào TK dở dang trước khi ghi nhận giá vốn)
    direct_accounts     varchar(200)  not null default '621,622,623,627',
    physical_unit       varchar(30),
    physical_total      numeric(18,4),
    -- Số liệu trước khi dùng phần mềm (luỹ kế đến ngày bắt đầu dùng phần mềm, chưa có trên sổ theo vụ việc)
    prior_cost          numeric(18,2) not null default 0,
    prior_revenue       numeric(18,2) not null default 0,
    prior_cost_recognized numeric(18,2) not null default 0,
    prior_billed        numeric(18,2) not null default 0,
    status              varchar(12)   not null default 'active' check (status in ('active', 'done')),
    note                varchar(1000),
    created_by          int,
    created_at          timestamptz   not null default now(),
    updated_by          int,
    updated_at          timestamptz,
    unique (company_id, job_id)
);

-- Dự toán theo lần điều chỉnh: doanh thu hợp đồng ban đầu (chưa thuế GTGT) + tổng chi phí dự toán; lần có hiệu lực mới nhất ≤ ngày ghi nhận được dùng.
create table if not exists construction_estimates (
    id                  serial primary key,
    construction_id     int           not null references construction_contracts(id) on delete cascade,
    effective_date      date          not null,
    base_revenue        numeric(18,2) not null check (base_revenue >= 0),
    total_cost          numeric(18,2) not null check (total_cost >= 0),
    reason              varchar(500)  not null,
    created_by          int,
    created_at          timestamptz   not null default now(),
    unique (construction_id, effective_date)
);

-- Khoản thay đổi / thưởng / thanh toán khác (đoạn 13–15): tính vào doanh thu khi đã được chấp thuận (đủ điều kiện) từ ngày chấp thuận.
create table if not exists construction_variations (
    id                  serial primary key,
    construction_id     int           not null references construction_contracts(id) on delete cascade,
    kind                varchar(10)   not null check (kind in ('variation', 'bonus', 'claim')),
    description         varchar(500)  not null,
    amount              numeric(18,2) not null,
    cost_change         numeric(18,2) not null default 0,
    status              varchar(10)   not null default 'pending' check (status in ('pending', 'approved', 'rejected')),
    decided_date        date,
    decided_by          int,
    decision_note       varchar(500),
    created_by          int,
    created_at          timestamptz   not null default now(),
    check (status = 'pending' or decided_date is not null)
);

-- Kỳ ghi nhận (luỹ kế đến ngày cuối kỳ); phiếu kế toán ghi phần chênh lệch với kỳ trước.
create table if not exists construction_periods (
    id                  serial primary key,
    construction_id     int           not null references construction_contracts(id) on delete cascade,
    period_end          date          not null,
    method              varchar(10)   not null,
    reliable            boolean       not null,
    total_revenue       numeric(18,2) not null,
    total_cost          numeric(18,2) not null,
    cost_incurred       numeric(18,2) not null,
    excluded_cost       numeric(18,2) not null default 0,
    excluded_note       varchar(500),
    survey_percent      numeric(9,4),
    physical_done       numeric(18,4),
    evidence            varchar(500),
    recoverable_cost    numeric(18,2),
    percent             numeric(9,4),
    billed              numeric(18,2) not null default 0,
    invoiced_revenue    numeric(18,2) not null default 0,
    cum_revenue         numeric(18,2) not null,
    cum_cost            numeric(18,2) not null,
    revenue_this        numeric(18,2) not null,
    cost_this           numeric(18,2) not null,
    voucher_id          bigint        references vouchers(id) on delete set null,
    created_by          int,
    created_at          timestamptz   not null default now(),
    unique (construction_id, period_end)
);
create index if not exists ix_construction_periods_voucher on construction_periods(voucher_id) where voucher_id is not null;
