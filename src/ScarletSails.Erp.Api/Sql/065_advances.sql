-- =====================================================================
-- 065_advances: theo dõi tạm ứng nhân viên (TK 141) — hạn hoàn ứng, nhắc quá hạn, giấy thanh toán tạm ứng.
-- Hạn hoàn ứng của một khoản tạm ứng = vouchers.due_date (ghi trên phiếu chi tạm ứng), trống thì ngày chứng từ + company_settings.advance_days.
-- Giấy thanh toán tạm ứng (mẫu 04-TT): phiếu kế toán chi phí Nợ 6xx / 1331 — Có 141 và chứng từ xử lý chênh lệch (thu hồi PT / BC, trừ lương PK
-- Nợ 3341, chi bù PC / BN Nợ 141) lập cùng lúc, đối trừ đích danh với khoản tạm ứng (debt_settlements). Xoá một trong hai chứng từ thì giấy
-- thanh toán tự xoá theo (các chứng từ còn lại vẫn là chứng từ thường).
-- =====================================================================

alter table company_settings add column advance_days int not null default 30 check (advance_days between 1 and 365);

alter table mail_settings add column remind_advance boolean not null default false;
alter table mail_settings add column remind_advance_days int not null default 7 check (remind_advance_days between 1 and 90);

create table advance_settlements (
    id               bigserial primary key,
    company_id       int           not null references companies(id) on delete cascade,
    partner_id       int           not null references partners(id),
    account          varchar(20)   not null,
    settle_date      date          not null,
    description      varchar(500),
    voucher_id       bigint        references vouchers(id) on delete cascade,   -- phiếu kế toán chi phí (null: chỉ thu hồi / trừ lương)
    diff_kind        varchar(10)   not null check (diff_kind in ('none', 'refund', 'payroll', 'pay')),
    diff_voucher_id  bigint        references vouchers(id) on delete cascade,   -- chứng từ xử lý chênh lệch
    advance_total    numeric(18,2) not null,          -- số tạm ứng được thanh toán (còn lại của các khoản đã chọn lúc lập)
    spent            numeric(18,2) not null,          -- số đã chi (gồm thuế GTGT) lúc lập
    advances         jsonb         not null default '[]',   -- các khoản tạm ứng đã chọn: chứng từ, ngày, số còn lại lúc lập, có chi dở kỳ trước không
    created_by       int,
    created_at       timestamptz   not null default now(),
    check (voucher_id is not null or diff_voucher_id is not null)
);
create index ix_advance_settlements_company on advance_settlements (company_id, settle_date desc);
create index ix_advance_settlements_voucher on advance_settlements (voucher_id);
create index ix_advance_settlements_diff on advance_settlements (diff_voucher_id);
