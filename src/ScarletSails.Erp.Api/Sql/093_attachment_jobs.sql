-- =====================================================================
-- 093_attachment_jobs: tệp đính kèm cho dự án, vụ việc, hợp đồng (hợp đồng ký, phụ lục, biên bản nghiệm thu…) — một loại chủ tệp mới như 078 / 080.
-- =====================================================================

alter table attachments add column job_id int references jobs(id) on delete cascade;
alter table attachments drop constraint attachments_one_owner;
alter table attachments add constraint attachments_one_owner
    check (num_nonnulls(voucher_id, order_id, asset_id, loan_id, partner_id, cash_request_id, job_id) = 1);
create index ix_attachments_job on attachments (job_id) where job_id is not null;
