-- =====================================================================
-- 064_fx_book_rate: tuỳ chọn tỷ giá ghi sổ của đơn vị.
-- transaction (mặc định): mọi dòng chứng từ ngoại tệ theo tỷ giá chứng từ, chênh lệch xử lý ở bước đánh giá tỷ giá cuối kỳ.
-- book: chi tiền ngoại tệ theo tỷ giá ghi sổ bình quân di động; thu hồi phải thu / trả nợ phải trả theo tỷ giá ghi sổ đích danh của đối tượng; chênh lệch so với
-- tỷ giá giao dịch ghi ngay 515 / 635 bằng dòng tự sinh (fx_adjust, nguyên tệ 0, vẫn mang loại tiền chứng từ trên sổ cái).
-- =====================================================================

alter table company_settings add column fx_rate_mode varchar(12) not null default 'transaction' check (fx_rate_mode in ('transaction', 'book'));

alter table voucher_lines add column fx_adjust boolean not null default false;
-- Dòng chênh lệch tự sinh: TK Nợ của dòng gốc (331, 642…) để báo cáo lưu chuyển tiền tệ xếp phần tiền chênh lệch cùng khoản chi / thu gốc,
-- còn vế 515 / 635 không bị coi là lãi vay / lãi đầu tư.
alter table voucher_lines add column fx_contra varchar(20);
