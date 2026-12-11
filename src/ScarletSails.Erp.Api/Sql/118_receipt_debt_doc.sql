-- 118: dòng chứng từ cộng công nợ vào chứng từ khác. Chứng từ nhận hoá đơn (NH, 117) ghi Có 331 tiền thuế của từng hoá đơn mua: tuổi nợ / đối trừ coi phần
-- thuế đó là của hoá đơn mua gốc (debt_voucher_id), không phải một khoản phải trả riêng. Trống = chứng từ của chính dòng.
alter table voucher_lines add column if not exists debt_voucher_id bigint references vouchers(id) on delete set null;
create index if not exists ix_voucher_lines_debt_voucher on voucher_lines(debt_voucher_id) where debt_voucher_id is not null;

-- Lần nhận đã có: ghép theo số hoá đơn mua ghi cuối diễn giải dòng ("… - MH…").
update voucher_lines l set debt_voucher_id = m.id
from invoice_receipts r join vouchers m on m.invoice_receipt_id = r.id
where l.voucher_id = r.voucher_id and l.debt_voucher_id is null and l.description like '% - ' || m.voucher_no;

-- Dòng đối trừ đã trỏ vào chứng từ NH: chuyển sang hoá đơn mua gốc khi lần nhận chỉ có một hoá đơn mua.
update debt_settlements s set invoice_voucher_id = (select m.id from vouchers m where m.invoice_receipt_id = r.id)
from invoice_receipts r
where s.invoice_voucher_id = r.voucher_id and (select count(*) from vouchers m where m.invoice_receipt_id = r.id) = 1;
