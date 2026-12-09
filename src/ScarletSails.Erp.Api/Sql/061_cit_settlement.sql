-- =====================================================================
-- 061_cit_settlement: bút toán chênh lệch quyết toán thuế TNDN năm (Nợ 8211 / Có 3334 hoặc ngược lại, ngày 31/12) lập từ màn Quyết toán 03/TNDN.
-- Theo dõi nộp thuế tách phần này thành kỳ "Quyết toán năm" hạn ngày cuối tháng thứ 3 năm sau (không gộp vào tạm nộp quý 4 hạn 30/01).
-- Xoá phiếu thì dòng đánh dấu tự xoá theo.
-- =====================================================================

create table cit_settlements (
    id          serial primary key,
    company_id  int           not null references companies(id) on delete cascade,
    year        int           not null,
    voucher_id  bigint        not null references vouchers(id) on delete cascade,
    amount      numeric(18,2) not null,          -- dương: phải nộp thêm; âm: giảm số đã ghi nhận
    created_by  int,
    created_at  timestamptz   not null default now(),
    unique (company_id, year)
);
create index ix_cit_settlements_voucher on cit_settlements (voucher_id);
