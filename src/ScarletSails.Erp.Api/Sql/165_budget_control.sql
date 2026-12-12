-- =====================================================================
-- 165_budget_control: kiểm soát ngân sách khi phát sinh (cam kết chi).
--   Dòng ngân sách thêm chiều bộ phận (mã thống kê, gồm mã con) bên cạnh TK (tiền tố), vụ việc, khoản mục phí (gồm khoản mục con).
--   Cam kết chi (tính trực tiếp từ chứng từ, không lưu sổ riêng):
--     đề nghị mua (PR) trạng thái "đang thực hiện", lần duyệt gần nhất không bị từ chối: phần chưa đặt mua (đơn mua đang thực hiện / hoàn thành);
--     đơn mua (PO) "đang thực hiện", lần duyệt gần nhất không bị từ chối: phần chưa lập hoá đơn mua đã ghi sổ;
--     đề nghị chi: đã gửi duyệt / đã duyệt, hoặc đã lập phiếu nhưng phiếu chưa ghi sổ.
--   Còn lại = ngân sách − thực hiện (sổ cái) − cam kết còn mở, trong kỳ kiểm tra (tháng / luỹ kế từ đầu năm / cả năm).
--   Dòng đề nghị mua / đơn mua có vụ việc, khoản mục phí riêng (đơn hàng chỉ có vụ việc đầu đơn cho đơn bán — 129);
--   dòng chứng từ hàng hoá có khoản mục phí (ghi xuống sổ cái như mã thống kê); đề nghị chi có khoản mục phí.
-- =====================================================================

alter table budget_lines  add column if not exists stat_code_id    int references stat_codes(id);
alter table order_lines   add column if not exists job_id          int references jobs(id);
alter table order_lines   add column if not exists expense_item_id int references expense_items(id);
alter table trade_lines   add column if not exists expense_item_id int references expense_items(id);
alter table cash_requests add column if not exists expense_item_id int references expense_items(id);

-- Tuỳ chọn kiểm soát của đơn vị: tắt / cảnh báo / chặn; kỳ kiểm tra; ngưỡng cảnh báo sớm (% ngân sách đã dùng).
create table if not exists budget_control_settings (
    company_id   int          primary key references companies(id) on delete cascade,
    mode         varchar(5)   not null default 'off' check (mode in ('off', 'warn', 'block')),
    period       varchar(5)   not null default 'ytd' check (period in ('month', 'ytd', 'year')),
    warn_percent numeric(5,2) check (warn_percent is null or (warn_percent > 0 and warn_percent < 100)),
    updated_by   int references users(id) on delete set null,
    updated_at   timestamptz  not null default now()
);

-- Nhật ký vượt ngân sách: người có quyền budget.override lưu chứng từ vượt khi đơn vị chọn "chặn" (ghi lý do).
create table if not exists budget_overrides (
    id              bigserial    primary key,
    company_id      int          not null references companies(id) on delete cascade,
    doc_kind        varchar(2)   not null check (doc_kind in ('PR', 'PO', 'CR')),
    order_id        int references orders(id) on delete set null,
    cash_request_id int references cash_requests(id) on delete set null,
    doc_no          varchar(40)  not null,
    user_id         int references users(id) on delete set null,
    reason          varchar(500) not null,
    details         text         not null,
    created_at      timestamptz  not null default now()
);
create index if not exists ix_budget_overrides on budget_overrides (company_id, created_at);

-- Phạm vi dữ liệu (164) cho đơn hàng: vụ việc của dòng (đề nghị mua / đơn mua) hoặc của đơn.
-- Chiều vụ việc áp dụng khi đơn hoặc một dòng có vụ việc; khi đó mọi dòng phải có vụ việc (dòng, không có thì của đơn) thuộc phạm vi.
create or replace function order_in_user_scope(p_order int, p_user int) returns boolean
language plpgsql stable as $$
declare
    c int; j int; wh int[]; jb int[]; sc int[]; applied int := 0;
begin
    select company_id, job_id into c, j from orders where id = p_order;
    if c is null then return false; end if;
    wh := user_scope_ids(c, p_user, 'warehouse');
    jb := user_scope_ids(c, p_user, 'job');
    sc := user_scope_ids(c, p_user, 'stat_code');
    if wh is null and jb is null and sc is null then return true; end if;
    if jb is not null and (j is not null or exists(select 1 from order_lines l where l.order_id = p_order and l.job_id is not null)) then
        if exists(select 1 from order_lines l where l.order_id = p_order
                  and (coalesce(l.job_id, j) is null or coalesce(l.job_id, j) <> all(jb))) then
            return false;
        end if;
        if j is not null and j <> all(jb) and not exists(select 1 from order_lines l where l.order_id = p_order) then return false; end if;
        applied := applied + 1;
    end if;
    if sc is not null then
        if not exists(select 1 from order_lines l where l.order_id = p_order)
           or exists(select 1 from order_lines l where l.order_id = p_order and (l.stat_code_id is null or l.stat_code_id <> all(sc))) then
            return false;
        end if;
        applied := applied + 1;
    end if;
    return applied > 0;
end $$;
