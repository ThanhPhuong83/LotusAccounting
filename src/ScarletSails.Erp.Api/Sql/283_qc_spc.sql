-- =====================================================================
-- 283_qc_spc: biểu đồ kiểm soát Shewhart (TCVN 9945-2:2013 / ISO 7870-2) cho chỉ tiêu định lượng và tỷ lệ đơn vị không phù hợp.
--   * qc_plan_criteria.subgroup_size: cỡ nhóm con n của chỉ tiêu định lượng (số đơn vị đo mỗi lần kiểm, 1–25).
--     Phiếu kiểm chép n lúc lập; n > 1 thì ghi đủ n giá trị (qc_inspection_values / qc_check_values), giá trị đo của chỉ tiêu là trung bình,
--     đạt khi mọi giá trị trong giới hạn yêu cầu.
--   * qc_spc_limits: giới hạn kiểm soát đã chốt (tính từ dữ liệu một khoảng thời gian, có thể loại nhóm con đã rõ nguyên nhân),
--     áp cho các nhóm con từ ngày hiệu lực; trước lần chốt đầu tiên biểu đồ dùng giới hạn thử tính từ chính dữ liệu đang xem.
--     Chỉ tiêu nhận diện theo kế hoạch + tên chỉ tiêu (kế hoạch lưu lại thì chỉ tiêu được lập lại, tên giữ nguyên).
-- =====================================================================
alter table qc_plan_criteria
    add column subgroup_size int not null default 1 check (subgroup_size between 1 and 25),
    add constraint qc_plan_criteria_subgroup check (kind = 'measure' or subgroup_size = 1);

alter table qc_inspection_results add column subgroup_size int not null default 1 check (subgroup_size between 1 and 25);
alter table qc_check_results      add column subgroup_size int not null default 1 check (subgroup_size between 1 and 25);

create table qc_inspection_values (
    inspection_id int           not null,
    seq           int           not null,
    idx           int           not null check (idx between 1 and 25),
    value         numeric(18,6) not null,
    primary key (inspection_id, seq, idx),
    foreign key (inspection_id, seq) references qc_inspection_results(inspection_id, seq) on delete cascade
);

create table qc_check_values (
    check_id int           not null,
    seq      int           not null,
    idx      int           not null check (idx between 1 and 25),
    value    numeric(18,6) not null,
    primary key (check_id, seq, idx),
    foreign key (check_id, seq) references qc_check_results(check_id, seq) on delete cascade
);

create table qc_spc_limits (
    id             serial        primary key,
    company_id     int           not null references companies(id) on delete cascade,
    plan_id        int           not null references qc_plans(id) on delete cascade,
    criterion      varchar(200)  not null default '',
    item_id        int           references items(id) on delete cascade,
    chart          varchar(6)    not null check (chart in ('i_mr', 'xbar_r', 'xbar_s', 'p')),
    subgroup_size  int           check (subgroup_size between 1 and 25),
    effective_from date          not null,
    center         numeric(24,10) not null,
    ucl            numeric(24,10),
    lcl            numeric(24,10),
    disp_center    numeric(24,10),
    disp_ucl       numeric(24,10),
    disp_lcl       numeric(24,10),
    sigma          numeric(24,10),
    data_from      date          not null,
    data_to        date          not null,
    subgroups      int           not null check (subgroups > 0),
    excluded       jsonb         not null default '[]',
    tests          smallint[]    not null default '{1}',
    note           varchar(500)  not null,
    created_by     int,
    created_at     timestamptz   not null default now(),
    check ((chart = 'p') = (criterion = '')),
    check ((chart = 'p') = (subgroup_size is null)),
    check (chart = 'p' or (ucl is not null and lcl is not null and disp_center is not null and disp_ucl is not null and disp_lcl is not null and sigma is not null)),
    check (data_from <= data_to)
);
create unique index ux_qc_spc_limits on qc_spc_limits (plan_id, criterion, coalesce(item_id, 0), chart, effective_from);
