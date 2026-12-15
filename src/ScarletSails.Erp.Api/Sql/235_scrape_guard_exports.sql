-- Hoàn thiện chống quét dữ liệu (237): hạn mức số tệp xuất mỗi ngày và tuỳ chọn đóng dấu người xuất lên cả biểu mẫu / báo cáo
-- (BCTC, tờ khai, bảng kê hoá đơn, biên bản đối chiếu...) xuất từ các điểm xuất riêng.
alter table scrape_guard_settings
    add column if not exists export_files_per_day int not null default 0 check (export_files_per_day between 0 and 100000),
    add column if not exists stamp_forms boolean not null default false;
