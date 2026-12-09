-- =====================================================================
-- 058_import_taxes: hoá đơn mua hàng nhập khẩu — tờ khai hải quan (số, ngày, tỷ giá tính thuế) và thuế khâu nhập khẩu từng dòng hàng:
-- trị giá tính thuế, thuế nhập khẩu (3333), thuế TTĐB hàng nhập khẩu (3332), thuế bảo vệ môi trường (3338) cộng vào giá kho;
-- thuế GTGT hàng nhập khẩu Nợ 1331 / Có 33312 (không phải trả người bán).
-- =====================================================================

alter table vouchers add column is_import boolean not null default false;
alter table vouchers add column customs_no varchar(50);
alter table vouchers add column customs_date date;
alter table vouchers add column customs_rate numeric(18,4);

alter table trade_lines add column customs_value numeric(18,2);              -- trị giá tính thuế (VND)
alter table trade_lines add column import_rate numeric(6,2);                 -- thuế suất nhập khẩu (%)
alter table trade_lines add column import_tax numeric(18,2) not null default 0;
alter table trade_lines add column excise_rate numeric(6,2);                 -- thuế suất TTĐB (%)
alter table trade_lines add column excise_tax numeric(18,2) not null default 0;
alter table trade_lines add column env_tax numeric(18,2) not null default 0;  -- thuế bảo vệ môi trường (số tiền)
alter table trade_lines add column import_vat numeric(18,2) not null default 0; -- thuế GTGT hàng nhập khẩu (VND)
