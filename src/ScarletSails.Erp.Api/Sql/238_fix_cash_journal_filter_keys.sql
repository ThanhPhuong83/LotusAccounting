-- Sổ nhật ký thu / chi tiền lưu mẫu lọc theo khoá màn thiếu "s" (cash/journal-receipt, cash/journal-payment) trong khi mã màn là
-- cash/journal-receipts / cash/journal-payments: mở mẫu lọc từ Trung tâm báo cáo chuyển tới màn không tồn tại. Đổi khoá các mẫu đã lưu.
update saved_filters set screen_key = 'cash/journal-receipts' where screen_key = 'cash/journal-receipt';
update saved_filters set screen_key = 'cash/journal-payments' where screen_key = 'cash/journal-payment';
