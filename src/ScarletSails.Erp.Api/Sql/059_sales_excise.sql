-- =====================================================================
-- 059_sales_excise: thuế tiêu thụ đặc biệt đầu ra và thuế xuất khẩu khi bán hàng.
-- Mặt hàng chịu TTĐB có thuế suất mặc định; dòng hoá đơn bán / hàng bán bị trả lại dùng lại cột excise_rate / excise_tax (058) cho TTĐB đầu ra
-- (giá bán đã gồm TTĐB: thuế = doanh số chưa GTGT × TS / (100 + TS)) và thêm thuế xuất khẩu. Hai thuế ghi giảm doanh thu (Có 3332 / 3333).
-- =====================================================================

alter table items add column excise_rate numeric(6,2);          -- thuế suất TTĐB (%) khi bán; trống = không chịu TTĐB

alter table trade_lines add column export_rate numeric(6,2);    -- thuế suất xuất khẩu (%)
alter table trade_lines add column export_tax numeric(18,2) not null default 0;
