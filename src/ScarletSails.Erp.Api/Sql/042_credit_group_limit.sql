-- Hạn mức nợ chung cả nhóm khách: tổng nợ (dư nợ + đơn bán chưa lập hoá đơn) của mọi thành viên không vượt mức này.
alter table partner_groups add column group_limit numeric(18,2) check (group_limit is null or group_limit >= 0);
