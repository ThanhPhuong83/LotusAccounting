-- 174: Bảng kê các hoá đơn điện tử đã lập sai — Mẫu số 01/BK-ĐCTT Phụ lục III Thông tư 91/2026/TT-BTC (khoản 1 Điều 10): một hoá đơn điều chỉnh /
-- thay thế cho nhiều hoá đơn lập sai của cùng người mua trong cùng tháng. Hoá đơn xử lý (einvoices.error_list_id) ghi XML TCHDon 3 / 4 + số, ngày bảng kê
-- (SBKCLQuan / NBKCLQuan — QĐ 1233/QĐ-CT).
create table if not exists einvoice_error_lists (
    id           serial primary key,
    company_id   int          not null references companies(id) on delete cascade,
    kind         varchar(10)  not null check (kind in ('adjust', 'replace')),
    list_no      varchar(50)  not null,
    list_date    date         not null,
    partner_id   int          not null references partners(id),
    reason_code  smallint     not null default 13 check (reason_code between 1 and 14),
    reason       varchar(500) not null,
    note         varchar(500),
    created_by   int,
    created_at   timestamptz  not null default now(),
    updated_at   timestamptz  not null default now(),
    constraint uq_einvoice_error_lists_no unique (company_id, list_no)
);

-- Hoá đơn lập sai trên bảng kê; điều chỉnh: chứng từ mang số chênh lệch (HD bổ sung / TL) của từng hoá đơn.
create table if not exists einvoice_error_list_items (
    list_id           int     not null references einvoice_error_lists(id) on delete cascade,
    line_no           int     not null,
    einvoice_id       bigint  not null references einvoices(id),
    adjust_voucher_id bigint  references vouchers(id),
    primary key (list_id, einvoice_id)
);
create index if not exists ix_einvoice_error_list_items_inv on einvoice_error_list_items(einvoice_id);
create unique index if not exists ux_einvoice_error_list_items_voucher on einvoice_error_list_items(adjust_voucher_id) where adjust_voucher_id is not null;

alter table einvoices add column if not exists error_list_id int references einvoice_error_lists(id);
create unique index if not exists ux_einvoices_error_list on einvoices(error_list_id) where error_list_id is not null and status <> 'cancelled';
