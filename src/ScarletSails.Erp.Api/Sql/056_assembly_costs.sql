-- Chi phí lắp ráp / tháo dỡ thêm (nhân công, thuê gia công, dịch vụ…) của lệnh: khi thực hiện lập phiếu kế toán Nợ 154 / Có TK đối ứng,
-- cộng vào giá trị nhập kho (TK 154 vẫn về 0 sau mỗi lệnh).
create table assembly_order_costs (
    id          serial primary key,
    order_id    int           not null references assembly_orders(id) on delete cascade,
    line_no     int           not null,
    description text,
    account     varchar(20)   not null,
    partner_id  int references partners(id),
    amount      numeric(18,2) not null check (amount > 0)
);
create index assembly_order_costs_order_idx on assembly_order_costs(order_id);
alter table assembly_orders add column cost_voucher_id bigint references vouchers(id) on delete set null;
