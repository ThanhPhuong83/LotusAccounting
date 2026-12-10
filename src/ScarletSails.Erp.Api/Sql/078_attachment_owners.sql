-- 078: Tệp đính kèm cho cả đơn hàng / báo giá, tài sản (TSCĐ, CCDC), khế ước vay, đối tượng (hợp đồng nguyên tắc, giấy phép…), không chỉ chứng từ.
-- Mỗi tệp thuộc đúng một chủ: thêm cột khoá ngoại theo từng loại (xoá chủ thì xoá luôn tệp), bỏ not null ở voucher_id.
alter table attachments alter column voucher_id drop not null;
alter table attachments add column order_id   int references orders(id) on delete cascade;
alter table attachments add column asset_id   int references fixed_assets(id) on delete cascade;
alter table attachments add column loan_id    int references loan_contracts(id) on delete cascade;
alter table attachments add column partner_id int references partners(id) on delete cascade;
alter table attachments add constraint attachments_one_owner
    check (num_nonnulls(voucher_id, order_id, asset_id, loan_id, partner_id) = 1);

create index ix_attachments_order   on attachments (order_id)   where order_id is not null;
create index ix_attachments_asset   on attachments (asset_id)   where asset_id is not null;
create index ix_attachments_loan    on attachments (loan_id)    where loan_id is not null;
create index ix_attachments_partner on attachments (partner_id) where partner_id is not null;
-- Báo cáo dung lượng tệp theo đơn vị / tháng.
create index ix_attachments_company on attachments (company_id, uploaded_at);
