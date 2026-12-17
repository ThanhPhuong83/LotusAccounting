-- =====================================================================
-- 272_production_quality: chất lượng trong sản xuất.
--   * defect_reasons: danh mục lý do hỏng, loại nào sửa được. production_report_defects: số hỏng / cần làm lại của một báo cáo công đoạn theo lý do.
--     company_settings.defect_reason_required: bắt ghi đủ lý do.
--   * production_operation_reports: rework_qty = số cần làm lại phát hiện ở công đoạn; rework_for_id = báo cáo làm lại cho công đoạn đã phát hiện lỗi (số đạt, hỏng của báo cáo này lấy từ số
--     chờ làm lại, ghi ở chính công đoạn đó; giờ làm ở công đoạn khác là dòng riêng có parent_id); asset_id = máy; qc_check_id = dòng điều chỉnh do kết luận kiểm (số đạt âm, chuyển sang hỏng / làm lại).
--   * routing_operations / production_order_operations.qc_required, qc_plan_id: công đoạn phải kiểm đạt mới làm công đoạn sau.
--   * qc_plans.usage: kế hoạch kiểm dùng khi nhập kho, tại công đoạn hay trước khi giao.
--   * qc_checks / qc_check_results: phiếu kiểm tại công đoạn (theo báo cáo công đoạn) và trước khi giao (theo phiếu giao, hoá đơn kiêm xuất kho, đơn nhận gia công). Không khoá tồn kho.
--     items.qc_delivery, partners.qc_delivery: mặt hàng, khách hàng phải kiểm trước khi giao.
--   * production_orders.is_rework, rework_of_id: lệnh làm lại, vật tư là chính hàng lỗi. qc_dispositions.kind = 'rework': xuất hàng không đạt vào lệnh làm lại.
--   * ncrs, ncr_actions, ncr_verifications: phiếu không phù hợp, việc khắc phục, kiểm lại hiệu lực (theo ISO 9001:2015 mục 8.7, 10.2).
-- =====================================================================

alter table company_settings add column defect_reason_required boolean not null default false;
alter table items    add column qc_delivery boolean not null default false;
alter table partners add column qc_delivery boolean not null default false;

create table defect_reasons (
    id          serial primary key,
    company_id  int          not null references companies(id) on delete cascade,
    code        varchar(30)  not null,
    name        varchar(200) not null,
    repairable  boolean      not null default false,
    note        varchar(500),
    is_active   boolean      not null default true,
    unique (company_id, code)
);

alter table qc_plans add column usage varchar(9) not null default 'receipt' check (usage in ('receipt', 'operation', 'delivery'));
alter table qc_plans drop constraint qc_plans_check;
alter table qc_plans add constraint qc_plans_check check (num_nonnulls(item_id, group_id) = 1 or (usage = 'operation' and num_nonnulls(item_id, group_id) = 0));
drop index ux_qc_plans_item;
drop index ux_qc_plans_group;
create unique index ux_qc_plans_item  on qc_plans (item_id, usage)  where item_id is not null and is_active and usage <> 'operation';
create unique index ux_qc_plans_group on qc_plans (group_id, usage) where group_id is not null and is_active and usage <> 'operation';

alter table routing_operations          add column qc_required boolean not null default false, add column qc_plan_id int references qc_plans(id) on delete set null;
alter table production_order_operations add column qc_required boolean not null default false, add column qc_plan_id int references qc_plans(id) on delete set null;

create table qc_checks (
    id             serial primary key,
    company_id     int           not null references companies(id) on delete cascade,
    check_no       varchar(30)   not null,
    kind           varchar(8)    not null check (kind in ('op', 'delivery')),
    check_date     date          not null,
    item_id        int           not null references items(id),
    quantity       numeric(18,3) not null check (quantity > 0),
    order_id       int           references production_orders(id) on delete cascade,
    operation_id   int           references production_order_operations(id) on delete cascade,
    report_id      int           references production_operation_reports(id) on delete cascade,
    voucher_id     bigint        references vouchers(id) on delete cascade,
    toll_order_id  int           references toll_orders(id) on delete cascade,
    recheck_of_id  int           references qc_checks(id) on delete cascade,
    plan_id        int           references qc_plans(id) on delete set null,
    status         varchar(8)    not null default 'pending' check (status in ('pending', 'done')),
    sample_qty     numeric(18,3) check (sample_qty >= 0),
    inspector      varchar(150),
    inspected_date date,
    result_note    text,
    accepted_qty   numeric(18,3),
    scrap_qty      numeric(18,3),
    rework_qty     numeric(18,3),
    rejected_qty   numeric(18,3),
    reject_reason  text,
    decided_date   date,
    decided_by     int,
    decided_at     timestamptz,
    created_at     timestamptz   not null default now(),
    updated_by     int,
    updated_at     timestamptz,
    unique (company_id, check_no),
    check ((kind = 'op') = (operation_id is not null)),
    check (kind = 'op' or num_nonnulls(voucher_id, toll_order_id) = 1),
    check ((status = 'done') = (decided_date is not null)),
    check (status = 'pending' or (accepted_qty >= 0 and rejected_qty >= 0 and accepted_qty + rejected_qty = quantity)),
    check (status = 'pending' or kind = 'delivery' or (scrap_qty >= 0 and rework_qty >= 0 and scrap_qty + rework_qty = rejected_qty))
);
create unique index ux_qc_checks_report on qc_checks (report_id) where report_id is not null;
create index ix_qc_checks_status on qc_checks (company_id, status);
create index ix_qc_checks_operation on qc_checks (operation_id) where operation_id is not null;
create index ix_qc_checks_voucher on qc_checks (voucher_id) where voucher_id is not null;
create index ix_qc_checks_toll on qc_checks (toll_order_id) where toll_order_id is not null;

create table qc_check_results (
    check_id  int           not null references qc_checks(id) on delete cascade,
    seq       int           not null,
    name      varchar(200)  not null,
    kind      varchar(8)    not null check (kind in ('check', 'measure')),
    unit      varchar(30),
    min_value numeric(18,6),
    max_value numeric(18,6),
    method    text,
    measured  numeric(18,6),
    passed    boolean,
    note      text,
    primary key (check_id, seq)
);

alter table production_operation_reports
    add column rework_qty    numeric(18,3) not null default 0,
    add column rework_for_id int references production_order_operations(id) on delete cascade,
    add column parent_id     int references production_operation_reports(id) on delete cascade,
    add column asset_id      int references fixed_assets(id) on delete set null,
    add column qc_check_id   int references qc_checks(id) on delete cascade;
alter table production_operation_reports drop constraint production_operation_reports_check;
alter table production_operation_reports drop constraint production_operation_reports_good_qty_check;
alter table production_operation_reports
    add constraint production_operation_reports_check check (good_qty + scrap_qty + rework_qty > 0 or machine_hours + labor_hours > 0 or qc_check_id is not null),
    add constraint production_operation_reports_good_qty_check check (good_qty >= 0 or qc_check_id is not null),
    add constraint production_operation_reports_rework_check check (rework_qty >= 0 and (rework_for_id is null or rework_qty = 0)),
    -- Giờ làm lại ở công đoạn khác: chỉ giờ, số lượng ghi ở công đoạn phát hiện lỗi.
    add constraint production_operation_reports_rework_for_check check (rework_for_id is null or rework_for_id = operation_id or good_qty + scrap_qty = 0);
create unique index ux_production_operation_reports_check on production_operation_reports (qc_check_id) where qc_check_id is not null;
create index ix_production_operation_reports_rework on production_operation_reports (rework_for_id) where rework_for_id is not null;

create table production_report_defects (
    report_id int           not null references production_operation_reports(id) on delete cascade,
    reason_id int           not null references defect_reasons(id),
    kind      varchar(6)    not null check (kind in ('scrap', 'rework')),
    quantity  numeric(18,3) not null check (quantity > 0),
    primary key (report_id, reason_id, kind)
);
create index ix_production_report_defects_reason on production_report_defects (reason_id);

alter table production_orders
    add column is_rework    boolean not null default false,
    add column rework_of_id int references production_orders(id) on delete set null;
create index ix_production_orders_rework on production_orders (rework_of_id) where rework_of_id is not null;

alter table qc_dispositions drop constraint qc_dispositions_kind_check;
alter table qc_dispositions add constraint qc_dispositions_kind_check check (kind in ('return', 'concession', 'scrap', 'transfer', 'rework'));
alter table qc_dispositions drop constraint qc_dispositions_check2;
alter table qc_dispositions add constraint qc_dispositions_check2 check ((kind in ('scrap', 'rework')) = (account is not null));
alter table qc_dispositions add column production_order_id int references production_orders(id);

create table ncrs (
    id                  serial primary key,
    company_id          int           not null references companies(id) on delete cascade,
    ncr_no              varchar(30)   not null,
    ncr_date            date          not null,
    source              varchar(10)   not null check (source in ('operation', 'receipt', 'delivery', 'customer', 'other')),
    title               varchar(250)  not null,
    description         text,
    severity            varchar(8)    not null default 'minor' check (severity in ('minor', 'major', 'critical')),
    item_id             int           references items(id),
    quantity            numeric(18,3) check (quantity > 0),
    lot_no              varchar(60),
    partner_id          int           references partners(id),
    production_order_id int           references production_orders(id) on delete set null,
    operation_id        int           references production_order_operations(id) on delete set null,
    reason_id           int           references defect_reasons(id),
    qc_check_id         int           references qc_checks(id) on delete set null,
    qc_inspection_id    int           references qc_inspections(id) on delete set null,
    crm_case_id         int           references crm_cases(id) on delete set null,
    rework_order_id     int           references production_orders(id) on delete set null,
    treatment           varchar(10)   check (treatment in ('rework', 'scrap', 'concession', 'return', 'other')),
    treatment_note      text,
    root_cause          text,
    no_action_reason    varchar(500),
    owner_id            int           references users(id) on delete set null,
    status              varchar(9)    not null default 'open' check (status in ('open', 'closed', 'cancelled')),
    closed_date         date,
    created_by          int,
    created_at          timestamptz   not null default now(),
    updated_by          int,
    updated_at          timestamptz,
    unique (company_id, ncr_no),
    check ((status = 'closed') = (closed_date is not null))
);
create index ix_ncrs_status on ncrs (company_id, status);
create index ix_ncrs_case on ncrs (crm_case_id) where crm_case_id is not null;

create table ncr_actions (
    id          serial primary key,
    ncr_id      int           not null references ncrs(id) on delete cascade,
    kind        varchar(10)   not null check (kind in ('contain', 'correct', 'prevent')),
    description varchar(1000) not null,
    assignee    varchar(150)  not null,
    due_date    date          not null,
    done_date   date,
    result      varchar(1000),
    created_at  timestamptz   not null default now()
);
create index ix_ncr_actions_ncr on ncr_actions (ncr_id);

create table ncr_verifications (
    id         serial primary key,
    ncr_id     int           not null references ncrs(id) on delete cascade,
    check_date date          not null,
    effective  boolean       not null,
    note       varchar(1000) not null,
    checked_by int,
    created_at timestamptz   not null default now()
);
create index ix_ncr_verifications_ncr on ncr_verifications (ncr_id);

alter table attachments add column ncr_id int references ncrs(id) on delete cascade;
alter table attachments drop constraint attachments_one_owner;
alter table attachments add constraint attachments_one_owner
    check (num_nonnulls(voucher_id, order_id, asset_id, loan_id, partner_id, cash_request_id, job_id, qc_inspection_id, close_task_id, bom_id, ncr_id) = 1);
create index ix_attachments_ncr on attachments (ncr_id) where ncr_id is not null;

create trigger trg_change_log after insert or update or delete on defect_reasons for each row execute function erp_change_log('id', '', '');
create trigger trg_change_log after insert or update or delete on ncrs for each row execute function erp_change_log('id', '', '');
