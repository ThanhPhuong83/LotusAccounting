-- =====================================================================
-- 145_commissions: hoa hồng nhân viên bán hàng.
--   commission_rules: chính sách — NV bán hàng (trống = mọi NV), mặt hàng / nhóm hàng (trống = mọi hàng), căn cứ doanh thu thuần hoặc lãi gộp, tỷ lệ %,
--     hiệu lực từ – đến. Dòng hoá đơn lấy chính sách khớp cụ thể nhất (NV + mặt hàng > NV + nhóm > NV > mặt hàng > nhóm > chung).
--   commission_postings: lần hạch toán hoa hồng (phiếu kế toán Nợ chi phí / Có phải trả NV); xoá phiếu xoá theo.
--   commission_posted_lines: số đã hạch toán theo từng hoá đơn × NV — lần sau chỉ hạch toán phần chênh (thu thêm tiền, trả lại hàng, sửa hoá đơn).
--     invoice_id không khoá ngoại: hoá đơn bị xoá thì số đã hạch toán vẫn còn để lần sau ghi giảm.
-- =====================================================================

create table if not exists commission_rules (
    id             serial primary key,
    company_id     int           not null references companies(id) on delete cascade,
    name           varchar(200)  not null,
    salesperson_id int references partners(id),
    item_group_id  int references item_groups(id),
    item_id        int references items(id),
    basis          varchar(10)   not null default 'revenue' check (basis in ('revenue', 'gross')),
    rate           numeric(7,3)  not null check (rate >= 0 and rate <= 100),
    from_date      date,
    to_date        date,
    is_active      boolean       not null default true,
    note           text,
    check (to_date is null or from_date is null or to_date >= from_date)
);

create table if not exists commission_postings (
    id          serial primary key,
    company_id  int           not null references companies(id) on delete cascade,
    voucher_id  bigint        not null references vouchers(id) on delete cascade,
    from_date   date          not null,
    to_date     date          not null,
    as_of       date          not null,
    mode        varchar(10)   not null check (mode in ('invoiced', 'collected')),
    total       numeric(18,2) not null,
    created_by  int,
    created_at  timestamptz   not null default now()
);

create table if not exists commission_posted_lines (
    posting_id     int           not null references commission_postings(id) on delete cascade,
    invoice_id     bigint        not null,
    salesperson_id int           not null references partners(id),
    amount         numeric(18,2) not null,
    primary key (posting_id, invoice_id, salesperson_id)
);
create index if not exists ix_commission_posted_invoice on commission_posted_lines (invoice_id, salesperson_id);
