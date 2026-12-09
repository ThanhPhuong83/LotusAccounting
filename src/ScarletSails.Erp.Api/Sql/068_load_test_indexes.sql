-- Kiểm thử tải (1 năm ~185 nghìn chứng từ, ~760 nghìn dòng sổ cái, ~390 nghìn dòng kho): chỉ mục còn thiếu / chưa đủ.

-- Chi phí mua về sau của lô (TradeService.LateCosts, màn lô hàng) nối stock_entries theo trade_line_id: không có chỉ mục → quét cả bảng
-- cho mỗi dòng xuất nhập trước xuất trước (12 ms ở 100 nghìn dòng kho, tăng theo dữ liệu mọi đơn vị).
create index if not exists ix_stock_trade_line on stock_entries(trade_line_id);

-- Giá xuất bình quân / hàng đợi nhập trước xuất trước cộng toàn bộ lịch sử nhập xuất của mặt hàng cho mỗi dòng: chỉ mục phủ đủ cột
-- để đọc thẳng từ chỉ mục (index only scan) — 2,5 ms → 0,5 ms ở ~1.000 dòng / mặt hàng. Thay chỉ mục cũ cùng khoá.
create index if not exists ix_stock_item_date_cover on stock_entries(company_id, item_id, posting_date)
    include (warehouse_id, voucher_type, voucher_id, trade_line_id, qty_in, qty_out, value_in, value_out);
drop index if exists ix_stock_item_date;
