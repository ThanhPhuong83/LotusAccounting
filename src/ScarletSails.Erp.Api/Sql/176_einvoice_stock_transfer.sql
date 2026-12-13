-- 176: Phiếu xuất kho điện tử — chứng từ được sử dụng và quản lý như hoá đơn (khoản 7 Điều 8 NĐ 254/2026/NĐ-CP): mẫu số 6, ký hiệu chữ N (phiếu xuất kho
-- kiêm vận chuyển nội bộ 03/XKNB) / B (phiếu xuất kho hàng gửi bán đại lý 04/HGĐL) — Phụ lục I TT 91/2026/TT-BTC; XML mục d, e Phần II QĐ 1233/QĐ-CT.
-- Lập từ phiếu chuyển kho (CK); thông tin vận chuyển (lệnh điều động / hợp đồng kinh tế, người vận chuyển, phương tiện, kho xuất / nhận, người nhận) lưu theo phiếu.
alter table einvoice_series drop constraint if exists einvoice_series_template_code_check;
alter table einvoice_series add constraint einvoice_series_template_code_check check (template_code in ('1', '2', '6'));
alter table einvoices add column if not exists transport jsonb;
