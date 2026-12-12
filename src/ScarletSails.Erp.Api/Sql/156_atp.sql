-- 156: kiểm tra khả năng đáp ứng đơn bán (available-to-promise). Không lưu kết quả — tính mỗi lần từ tồn kho, đơn bán / đơn mua đang mở, lệnh sản xuất
-- đang thực hiện, chứng từ kho ngày sau (cùng nguồn với MRP, không gồm dự báo / đề nghị mua).
-- atp_check: hiện dải kiểm tra trên đơn bán hàng và việc cần làm "đơn bán không đủ hàng giao đúng hạn";
-- atp_warn_days: việc cần làm nhắc các dòng đơn bán có hạn giao trong số ngày này (cả đã quá hạn) mà không đủ hàng.
alter table company_settings add column if not exists atp_check boolean not null default true;
alter table company_settings add column if not exists atp_warn_days int not null default 7 check (atp_warn_days between 0 and 90);
