-- 080: Tệp đính kèm cho đề nghị thu / chi (hoá đơn, báo giá, bảng kê kèm đề nghị — người duyệt xem trước khi duyệt)
-- và hạn mức dung lượng tệp đính kèm của đơn vị (tệp nằm trong CSDL nên sao lưu lớn theo).
alter table attachments add column cash_request_id int references cash_requests(id) on delete cascade;
alter table attachments drop constraint attachments_one_owner;
alter table attachments add constraint attachments_one_owner
    check (num_nonnulls(voucher_id, order_id, asset_id, loan_id, partner_id, cash_request_id) = 1);
create index ix_attachments_cash_request on attachments (cash_request_id) where cash_request_id is not null;

-- Hạn mức tổng dung lượng tệp đính kèm của đơn vị (MB); null = không giới hạn. Vượt thì không nhận tệp mới.
alter table company_settings add column attachment_quota_mb int check (attachment_quota_mb between 1 and 1048576);
