-- 129: đơn đặt hàng bán là đối tượng tập hợp chi phí — đơn gắn một vụ việc (tạo từ đơn hoặc chọn vụ việc có sẵn); mỗi vụ việc thuộc tối đa một đơn.
-- Hoá đơn / phiếu xuất lập theo đơn nhận vụ việc của đơn cho dòng chưa ghi vụ việc → doanh thu, giá vốn, chi phí theo đơn hàng; tính giá thành theo vụ việc.
alter table orders add column if not exists job_id int references jobs(id) on delete set null;
create unique index if not exists ux_orders_job on orders (job_id) where job_id is not null;
