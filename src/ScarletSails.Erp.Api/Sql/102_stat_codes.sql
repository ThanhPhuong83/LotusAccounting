-- =====================================================================
-- 102_stat_codes: mã thống kê — danh mục tự đặt (cây: mã cha để xếp nhóm danh mục) để theo dõi số liệu theo tiêu chí riêng của đơn vị
-- (kênh bán, khu vực, hạng mục…) ngoài đối tượng / vụ việc / khoản mục phí. Gắn vào dòng chứng từ tiền / phiếu kế toán (cùng sổ cái);
-- báo cáo Tổng hợp phát sinh theo mã thống kê.
-- =====================================================================

create table stat_codes (
    id          serial primary key,
    company_id  int          not null references companies(id) on delete cascade,
    code        varchar(30)  not null,
    name        varchar(200) not null,
    parent_id   int references stat_codes(id),
    note        text,
    is_active   boolean      not null default true,
    unique (company_id, code)
);

alter table voucher_lines add column stat_code_id int references stat_codes(id);
alter table ledger_entries add column stat_code_id int references stat_codes(id);
create index ix_ledger_stat_code on ledger_entries (company_id, stat_code_id) where stat_code_id is not null;
