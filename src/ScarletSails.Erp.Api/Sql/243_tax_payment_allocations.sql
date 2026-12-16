-- 243: loại thuế và kỳ tính thuế của tiền nộp thuế (Nợ 333x / Có 11x). Thuế GTGT, TNDN nộp thay nhà thầu dùng chung TK 33311 / 3334 với thuế của đơn vị, nên số đã
-- nộp tách theo bảng này. Ghi riêng với dòng chứng từ: gán / sửa được cho chứng từ đã ghi sổ (kể cả kỳ đã khoá) mà không đổi sổ cái.
-- Một chứng từ có thể nộp nhiều loại / nhiều kỳ. Phần chưa ghi: coi là thuế của đơn vị, trừ vào kỳ có hạn sớm trước (như trước đây).
create table if not exists tax_payment_allocations (
    id          bigserial primary key,
    company_id  int           not null references companies(id) on delete cascade,
    voucher_id  bigint        not null references vouchers(id) on delete cascade,
    kind        varchar(20)   not null,
    -- M tháng, Q quý, Y quyết toán năm, D từng lần phát sinh (ngày), O số dư đầu kỳ; trống = chỉ biết loại thuế, chưa chỉ định kỳ.
    period_type char(1)       check (period_type in ('M', 'Q', 'Y', 'D', 'O')),
    period_end  date,
    amount      numeric(18,2) not null check (amount > 0),
    created_by  int,
    created_at  timestamptz   not null default now(),
    check ((period_type is null) = (period_end is null))
);
create index if not exists ix_tax_payment_allocations_voucher on tax_payment_allocations(voucher_id);
create index if not exists ix_tax_payment_allocations_company on tax_payment_allocations(company_id, kind);

-- Thuế nhà thầu nước ngoài: D = khai theo từng lần phát sinh (hạn ngày thứ 10), M = đã đăng ký khai theo tháng (hạn ngày 20 tháng sau).
alter table company_settings add column if not exists contractor_tax_period char(1) not null default 'D' check (contractor_tax_period in ('D', 'M'));
