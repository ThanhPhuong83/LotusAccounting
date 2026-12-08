-- =====================================================================
-- 020_opening_invoices: công nợ đầu kỳ chi tiết theo từng hoá đơn (số hoá đơn, ngày, hạn thanh toán, số còn nợ)
-- để theo dõi tuổi nợ / quá hạn ngay từ ngày bắt đầu dùng phần mềm.
-- Chỉ là chi tiết của số dư đầu kỳ TK công nợ × đối tượng (opening_balances) — không ghi sổ;
-- phần số dư chưa chi tiết hết được báo cáo tuổi nợ coi là một khoản "số dư đầu kỳ chưa chi tiết".
-- =====================================================================

create table opening_invoices (
    id           serial primary key,
    company_id   int           not null references companies(id) on delete cascade,
    account      varchar(20)   not null,
    partner_id   int           not null references partners(id),
    invoice_no   varchar(40)   not null,
    invoice_date date          not null,
    due_date     date,
    amount       numeric(18,2) not null check (amount > 0),
    note         varchar(250)
);
create unique index ux_opening_invoices on opening_invoices (company_id, account, partner_id, invoice_no);
create index ix_opening_invoices_partner on opening_invoices (partner_id);
