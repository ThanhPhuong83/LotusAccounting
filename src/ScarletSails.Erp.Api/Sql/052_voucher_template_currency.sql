-- Mẫu chứng từ định kỳ bằng ngoại tệ: số tiền dòng là nguyên tệ; tỷ giá mỗi kỳ theo rate_mode:
-- day = tỷ giá danh mục gần nhất đến ngày lập, book = tỷ giá ghi sổ bình quân của TK tiền (phiếu chi / giấy báo nợ chi từ quỹ, tài khoản ngoại tệ),
-- fixed = fixed_rate (tỷ giá cố định theo hợp đồng).
alter table voucher_templates add column currency char(3) not null default 'VND' references currencies(code);
alter table voucher_templates add column rate_mode varchar(10) not null default 'day' check (rate_mode in ('day', 'book', 'fixed'));
alter table voucher_templates add column fixed_rate numeric(18,4) check (fixed_rate is null or fixed_rate > 0);
