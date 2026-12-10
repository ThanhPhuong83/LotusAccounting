-- =====================================================================
-- 090_lot_expiry: hạn dùng theo lô (C5). Mặt hàng "theo dõi hạn dùng" (bắt buộc tính giá đích danh — mỗi lần xuất chọn lô): dòng nhập
-- (mua, nhập khác, hàng bán trả lại) và tồn đầu kỳ theo lô mang số lô + hạn dùng; chọn lô tự động theo hạn sớm nhất trước (FEFO); hoá đơn bán
-- không xuất lô đã hết hạn; báo cáo tồn kho theo lô / hạn dùng; việc cần làm báo lô sắp / đã hết hạn còn tồn (số ngày báo trước: tuỳ chọn đơn vị).
-- =====================================================================

alter table items add column track_expiry boolean not null default false;
alter table trade_lines add column lot_no varchar(60);
alter table trade_lines add column expiry_date date;
alter table item_openings add column expiry_date date;
alter table company_settings add column expiry_warn_days int not null default 30 check (expiry_warn_days between 1 and 365);
