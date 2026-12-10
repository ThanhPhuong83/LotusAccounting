-- =====================================================================
-- 096_expense_items: quản trị phí — danh mục khoản mục phí (cây: khoản mục cha gom báo cáo) gắn vào dòng chứng từ thu / chi / phiếu kế toán
-- (cùng sổ cái), báo cáo chi phí theo khoản mục phí × tháng và kế hoạch / ngân sách theo khoản mục phí.
-- =====================================================================

create table expense_items (
    id          serial primary key,
    company_id  int          not null references companies(id) on delete cascade,
    code        varchar(30)  not null,
    name        varchar(200) not null,
    parent_id   int references expense_items(id),
    note        text,
    is_active   boolean      not null default true,
    unique (company_id, code)
);

alter table voucher_lines add column expense_item_id int references expense_items(id);
alter table ledger_entries add column expense_item_id int references expense_items(id);
create index ix_ledger_expense_item on ledger_entries (company_id, expense_item_id) where expense_item_id is not null;
