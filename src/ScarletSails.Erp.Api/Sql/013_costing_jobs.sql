-- =====================================================================
-- 013_costing_jobs: giá thành theo đối tượng tập hợp chi phí (vụ việc).
-- Dòng hạch toán có thể ghi vụ việc riêng cho bên Có (phân bổ chi phí chung không theo vụ việc vào 154 của từng vụ việc:
-- Nợ 154 [vụ việc A] / Có 627 [không vụ việc]). credit_job_split = false: hai bên cùng job_id như cũ.
-- =====================================================================
alter table voucher_lines add column credit_job_split boolean not null default false;
alter table voucher_lines add column credit_job_id int references jobs(id);
