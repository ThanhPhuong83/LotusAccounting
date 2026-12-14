-- 198: Xuất nền CSV báo cáo phân tích — đuôi tệp của việc xuất (xlsx; csv; zip = CSV lớn đã nén). Việc CSV ghi 'csv' khi đưa vào hàng chờ,
-- tác vụ nền đổi thành 'zip' khi tệp vượt ngưỡng nén (ReportExport:CsvZipAboveMB).
alter table report_exports add column file_ext varchar(5) not null default 'xlsx' check (file_ext in ('xlsx', 'csv', 'zip'));
