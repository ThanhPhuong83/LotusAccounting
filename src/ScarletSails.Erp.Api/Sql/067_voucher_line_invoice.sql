-- Hoá đơn của dòng thuế GTGT ghi tay (Nợ 133 / Có 33311): ký hiệu, số, ngày, tên + MST người bán (đầu vào) / người mua (đầu ra)
-- khi khác thông tin đầu chứng từ — ví dụ giấy thanh toán tạm ứng có nhiều hoá đơn của nhiều người bán, đối tượng chứng từ là nhân viên.
-- Bảng kê hoá đơn, tờ khai GTGT lấy theo dòng khi dòng có các trường này.
alter table voucher_lines
    add column invoice_series       varchar(20),
    add column invoice_no           varchar(30),
    add column invoice_date         date,
    add column invoice_partner_name varchar(250),
    add column invoice_tax_code     varchar(20);

create index ix_voucher_lines_invoice on voucher_lines (invoice_tax_code, invoice_no) where invoice_no is not null;
