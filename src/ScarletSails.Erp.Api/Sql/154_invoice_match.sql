-- 154: đối chiếu hoá đơn mua với đơn mua theo dung sai, lệch thì chặn thanh toán.
-- Bật ở tuỳ chọn đơn vị (invoice_match): lưu / ghi sổ hoá đơn mua (MH) có dòng theo đơn mua thì so đơn giá sau chiết khấu (cao hơn đơn mua quá
-- match_price_percent %) và số lượng luỹ kế đã lên hoá đơn đã ghi sổ (vượt số đặt quá match_qty_percent %). Lệch → vouchers.match_issues (các dòng lệch,
-- mỗi dòng một câu); hoá đơn đã ghi sổ có match_issues và chưa gỡ chặn (payment_released_at null) là "chặn thanh toán": không đối trừ / lập phiếu chi
-- từ hoá đơn / đề xuất thanh toán được. Gỡ chặn cần quyền payment.release (ghi người, lúc, lý do); nội dung lệch đổi khi sửa hoá đơn → gỡ chặn hết hiệu lực.
alter table company_settings add column if not exists invoice_match boolean not null default false;
alter table company_settings add column if not exists match_price_percent numeric(5,2) not null default 0
    check (match_price_percent between 0 and 100);
alter table company_settings add column if not exists match_qty_percent numeric(5,2) not null default 0
    check (match_qty_percent between 0 and 100);

alter table vouchers add column if not exists match_issues text;
alter table vouchers add column if not exists payment_released_by int references users(id) on delete set null;
alter table vouchers add column if not exists payment_released_at timestamptz;
alter table vouchers add column if not exists payment_release_note varchar(500);

create index if not exists ix_vouchers_payment_blocked on vouchers (company_id) where match_issues is not null and payment_released_at is null;
