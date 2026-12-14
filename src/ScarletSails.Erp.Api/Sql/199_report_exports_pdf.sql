-- 199: Xuất nền PDF nhiều tệp báo cáo phân tích — thêm đuôi 'pdf' (một phần); nhiều phần lưu 'zip' như CSV lớn. Định dạng yêu cầu đọc từ request->>'format'.
alter table report_exports drop constraint report_exports_file_ext_check;
alter table report_exports add constraint report_exports_file_ext_check check (file_ext in ('xlsx', 'csv', 'zip', 'pdf'));
