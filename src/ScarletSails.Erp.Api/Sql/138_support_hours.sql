-- 138: giờ hỗ trợ của hotline mặc định (137). Chỉ điền khi hotline vẫn là số mặc định và chưa ghi giờ hỗ trợ (không ghi đè thiết lập của quản trị).
update support_settings set hotline_note = '8h–17h30, T2–T6', updated_at = now()
where id = 1 and hotline = '1900 6868' and hotline_note is null;
