-- 137: thông tin hỗ trợ mặc định (hotline, trang hướng dẫn). Không ghi đè nếu quản trị đã thiết lập (Hệ thống › Thông tin hỗ trợ):
-- chỉ điền khi chưa có dòng hoặc dòng đang trống cả hotline lẫn link hướng dẫn.
insert into support_settings (id, hotline, guide_url, guide_label, updated_at)
values (1, '1900 6868', 'https://huongdan.scarletsails.vn', 'Hướng dẫn sử dụng', now())
on conflict (id) do update set hotline = excluded.hotline, guide_url = excluded.guide_url, guide_label = excluded.guide_label, updated_at = now()
where support_settings.hotline is null and support_settings.guide_url is null;
