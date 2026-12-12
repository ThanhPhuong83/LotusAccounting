-- =====================================================================
-- 169_cycle_counts: kiểm kê kho luân phiên (đếm vòng) theo phân loại ABC.
--   cycle_count_policies: chính sách của đơn vị — tiêu chí phân loại (giá trị xuất / số lần xuất trong N tháng), ngưỡng luỹ kế A / B (%),
--     số lần đếm / năm của từng nhóm, dung sai chênh lệch số lượng (%) từng nhóm + giá trị chênh lệch tối đa, ngày bắt đầu lịch, đếm mù.
--   abc_runs: lần phân loại (tham số + số mặt hàng mỗi nhóm); item_abc: nhóm hiện tại của mặt hàng (tự động theo lần phân loại gần nhất
--     hoặc gán tay có lý do — lần phân loại sau giữ nhóm gán tay, chỉ cập nhật nhóm tính được).
--   stocktakes.cycle / blind: biên bản đếm luân phiên (chỉ một số mặt hàng), đếm mù (ẩn số sổ sách đến khi nhập đủ số thực tế);
--   stocktake_lines.abc_class: nhóm lúc lập biên bản (tính độ chính xác, dung sai).
-- Kiểm kê luân phiên không thay thế kiểm kê cuối kỳ kế toán năm (Luật Kế toán 2015, Điều 40).
-- =====================================================================

create table if not exists cycle_count_policies (
    company_id    int           primary key references companies(id) on delete cascade,
    basis         varchar(10)   not null default 'value' check (basis in ('value', 'hits')),
    months        int           not null default 12 check (months between 1 and 36),
    a_pct         numeric(5,2)  not null default 80 check (a_pct > 0 and a_pct < 100),
    b_pct         numeric(5,2)  not null default 95 check (b_pct > 0 and b_pct <= 100),
    counts_a      int           not null default 12 check (counts_a between 1 and 365),
    counts_b      int           not null default 4 check (counts_b between 1 and 365),
    counts_c      int           not null default 1 check (counts_c between 1 and 365),
    tol_a         numeric(6,2)  not null default 0 check (tol_a >= 0),
    tol_b         numeric(6,2)  not null default 2 check (tol_b >= 0),
    tol_c         numeric(6,2)  not null default 5 check (tol_c >= 0),
    tol_value     numeric(18,2) not null default 0 check (tol_value >= 0),
    start_date    date,
    blind         boolean       not null default true,
    updated_by    int,
    updated_at    timestamptz,
    check (b_pct > a_pct)
);

create table if not exists abc_runs (
    id          serial primary key,
    company_id  int           not null references companies(id) on delete cascade,
    as_of       date          not null,
    basis       varchar(10)   not null,
    months      int           not null,
    a_pct       numeric(5,2)  not null,
    b_pct       numeric(5,2)  not null,
    items       int           not null default 0,
    a_count     int           not null default 0,
    b_count     int           not null default 0,
    c_count     int           not null default 0,
    total       numeric(18,2) not null default 0,
    created_by  int,
    created_at  timestamptz   not null default now()
);
create index if not exists ix_abc_runs_company on abc_runs (company_id, id desc);

create table if not exists item_abc (
    item_id         int           primary key references items(id) on delete cascade,
    company_id      int           not null references companies(id) on delete cascade,
    abc_class       char(1)       not null check (abc_class in ('A', 'B', 'C')),
    computed_class  char(1)       check (computed_class in ('A', 'B', 'C')),
    metric          numeric(18,2) not null default 0,
    share           numeric(9,4),
    cum_share       numeric(9,4),
    rank            int,
    run_id          int           references abc_runs(id) on delete set null,
    manual          boolean       not null default false,
    reason          text,
    updated_by      int,
    updated_at      timestamptz
);
create index if not exists ix_item_abc_company on item_abc (company_id);

alter table stocktakes add column if not exists cycle boolean not null default false;
alter table stocktakes add column if not exists blind boolean not null default false;
alter table stocktake_lines add column if not exists abc_class char(1);
