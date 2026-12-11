-- 123: một hoá đơn điện tử cho nhiều chứng từ bán hàng (bán nhiều lần trong kỳ, xuất hoá đơn gộp).
-- einvoices.voucher_id là chứng từ chính (sớm nhất); các chứng từ gộp thêm ở bảng này. Số hoá đơn phát hành ghi lên mọi chứng từ của hoá đơn.
create table if not exists einvoice_vouchers (
    einvoice_id bigint not null references einvoices(id) on delete cascade,
    voucher_id  bigint not null references vouchers(id) on delete cascade,
    primary key (einvoice_id, voucher_id)
);
create index if not exists ix_einvoice_vouchers_voucher on einvoice_vouchers (voucher_id);
