-- =====================================================================
-- 015_cost_by_warehouse: tính giá xuất kho theo từng kho (tuỳ chọn của đơn vị).
--  * false (mặc định, như cũ): bình quân / nhập trước xuất trước trên toàn đơn vị, chuyển kho mang giá chung.
--  * true: bình quân (tức thời và cả tháng) / hàng đợi nhập trước xuất trước riêng từng kho; chuyển kho là xuất khỏi kho đi
--    theo giá kho đi và nhập vào kho đến với đúng giá trị đó. Đổi cách tính thì chạy lại Tính giá xuất kho các tháng chưa khoá.
-- =====================================================================

alter table companies add column cost_by_warehouse boolean not null default false;
