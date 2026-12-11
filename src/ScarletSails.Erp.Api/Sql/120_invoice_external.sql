-- 120: hoá đơn bán đã xuất ngoài phần mềm (nhập từ tệp XML hoá đơn điện tử đơn vị xuất trên cổng nhà cung cấp hoá đơn): không phát hành hoá đơn điện tử lại.
alter table vouchers add column if not exists invoice_external boolean not null default false;
