-- 121: khế ước cho vay — cùng bảng khế ước, chiều 'lend': gốc TK 128x / 228x (Nợ khi giải ngân, Có khi thu hồi), lãi 515, lãi dự thu Nợ 1388 / Có 515.
alter table loan_contracts add column if not exists direction varchar(6) not null default 'borrow' check (direction in ('borrow', 'lend'));
