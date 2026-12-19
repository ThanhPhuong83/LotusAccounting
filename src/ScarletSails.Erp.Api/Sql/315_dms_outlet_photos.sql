-- 315: ảnh mặt tiền của điểm bán (DMS): tệp đính kèm thuộc chính điểm bán — nhân viên chụp trên điện thoại khi đang ở điểm, văn phòng thêm / xoá ở màn Điểm bán.
-- Không xoá theo thời hạn lưu của lần ghé (ảnh địa điểm kinh doanh, như toạ độ điểm bán).
alter table attachments add column dms_outlet_id int references dms_outlets(partner_id) on delete cascade;
alter table attachments drop constraint attachments_one_owner;
alter table attachments add constraint attachments_one_owner
    check (num_nonnulls(voucher_id, order_id, asset_id, loan_id, partner_id, cash_request_id, job_id, qc_inspection_id, close_task_id, bom_id, ncr_id,
                        dms_visit_id, dms_request_id, dms_outlet_id) = 1);
create index ix_attachments_dms_outlet on attachments (dms_outlet_id) where dms_outlet_id is not null;

-- Ảnh của đề xuất điểm mới đã duyệt trước đây chuyển sang điểm bán (từ 315 duyệt đề xuất thì chuyển ngay).
update attachments t set dms_outlet_id = o.partner_id, dms_request_id = null
from dms_outlet_requests q join dms_outlets o on o.partner_id = q.partner_id
where t.dms_request_id = q.id and q.kind = 'new' and q.status = 'approved';
