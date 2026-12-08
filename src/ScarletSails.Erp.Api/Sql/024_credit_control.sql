-- =====================================================================
-- 024_credit_control: kiểm soát hạn mức nợ khách hàng (partners.credit_limit) khi ghi sổ hoá đơn bán / lưu đơn bán hàng.
-- mode: off = không kiểm, warn = chỉ cảnh báo (mặc định khi chưa cấu hình), block = chặn (người có quyền credit.override duyệt vượt).
-- block_overdue: chặn cả khi khách còn nợ quá hạn quá grace_days ngày.
-- =====================================================================

create table credit_settings (
    company_id    int          primary key references companies(id) on delete cascade,
    mode          varchar(10)  not null default 'warn' check (mode in ('off', 'warn', 'block')),
    block_overdue boolean      not null default true,
    grace_days    int          not null default 0 check (grace_days between 0 and 365),
    updated_by    int,
    updated_at    timestamptz  not null default now()
);
