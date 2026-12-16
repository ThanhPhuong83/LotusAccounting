-- 242: nhập kho thành phẩm ngay khi báo hoàn thành lệnh sản xuất theo giá tạm tính; tính giá thành tháng lấy lại đơn giá thực tế của chính phiếu nhập đó.
-- Tuỳ chọn theo đơn vị (mặc định tắt — thành phẩm vẫn nhập kho ngày cuối tháng khi tính giá thành như trước).
alter table company_settings add column if not exists completion_receipt boolean not null default false;
-- Nguồn giá tạm tính khi người báo không ghi giá: standard = giá thành định mức còn hiệu lực, không có thì giá thành thực tế gần nhất; last = ngược lại.
alter table company_settings add column if not exists completion_price varchar(10) not null default 'standard' check (completion_price in ('standard', 'last'));

-- Phiếu nhập kho lập theo lần báo hoàn thành (mỗi lần báo × thành phẩm một phiếu) và giá tạm tính của phiếu (huỷ tính giá thành thì trả về giá này).
alter table production_completions add column if not exists receipt_voucher_id bigint references vouchers(id) on delete set null;
alter table production_completions add column if not exists provisional_cost numeric(18,2);
create unique index if not exists ux_production_completions_receipt on production_completions(receipt_voucher_id) where receipt_voucher_id is not null;
