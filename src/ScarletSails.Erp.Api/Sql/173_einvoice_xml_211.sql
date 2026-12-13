-- 173: Định dạng hoá đơn điện tử 2.1.1 (Quyết định 1233/QĐ-CT ngày 27/8/2026 của Cục Thuế): mã lý do điều chỉnh / thay thế (thẻ LDDCTThe,
-- Phụ lục XVII, mã 1–14) trên hoá đơn điều chỉnh / thay thế. Null = mặc định theo loại (thay thế 13 — máy tính tiền 14; điều chỉnh 13).
alter table einvoices add column if not exists adjust_reason smallint;
alter table einvoices drop constraint if exists ck_einvoices_adjust_reason;
alter table einvoices add constraint ck_einvoices_adjust_reason check (adjust_reason is null or (adjust_reason between 1 and 14 and kind <> 'original'));
