-- Kiểm kê quỹ ngoại tệ (mẫu 08b-TT) trên cùng bảng kiểm kê quỹ: mỗi bảng một loại tiền.
-- Bảng ngoại tệ: book_fc / counted_fc là nguyên tệ; book_balance / counted_amount là VNĐ (giá trị ghi sổ);
-- rate = tỷ giá quy đổi phần chênh lệch (mặc định tỷ giá ghi sổ bình quân của quỹ). Bảng VND giữ nguyên như cũ.
alter table cash_counts add column currency char(3) not null default 'VND' references currencies(code);
alter table cash_counts add column book_fc numeric(18,2) not null default 0;
alter table cash_counts add column counted_fc numeric(18,2) not null default 0;
alter table cash_counts add column rate numeric(18,4);
