-- =====================================================================
-- 008_trade_fx: mua, bán bằng ngoại tệ; phân bổ chi phí mua vào giá kho.
--  * trade_lines: tiền hàng / chiết khấu / thuế lưu theo nguyên tệ của chứng từ (như cũ với VND);
--    net_vnd, vat_vnd là số quy đổi dùng cho bảng kê, sổ chi tiết; extra_cost là chi phí mua được phân bổ (VND).
--  * trade_costs: chi phí mua (vận chuyển, bảo hiểm, thuế nhập khẩu…) của hoá đơn mua, phân bổ theo giá trị / số lượng.
-- =====================================================================

alter table trade_lines add column net_vnd numeric(18,2) not null default 0;
alter table trade_lines add column vat_vnd numeric(18,2) not null default 0;
alter table trade_lines add column extra_cost numeric(18,2) not null default 0;
update trade_lines set net_vnd = amount - discount_amount, vat_vnd = vat_amount;

alter table vouchers add column cost_method varchar(10);   -- value / quantity (chỉ hoá đơn mua có chi phí)

create table trade_costs (
    id          bigserial primary key,
    voucher_id  bigint        not null references vouchers(id) on delete cascade,
    line_no     int           not null,
    description varchar(300),
    account     varchar(20)   not null,   -- TK Có: 331 (nhà cung cấp dịch vụ), 3333 (thuế NK), 111/112…
    partner_id  int references partners(id),
    amount      numeric(18,2) not null check (amount > 0)   -- VND
);
create index ix_trade_costs_voucher on trade_costs (voucher_id);
