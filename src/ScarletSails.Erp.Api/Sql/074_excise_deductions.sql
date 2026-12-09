-- =====================================================================
-- 074_excise_deductions: thuế TTĐB được khấu trừ của nguyên liệu (tờ khai 01/TTĐB theo tháng).
--  Số khấu trừ tính tự động (nguyên liệu dùng = hàng chịu TTĐB bán ra × định mức, theo nhập trước xuất trước các lần nhập nguyên liệu có TTĐB đã
--  nộp khâu nhập khẩu / đã trả khi mua của cơ sở sản xuất — trade_lines.excise_tax của hoá đơn mua). Bảng này chỉ lưu bút toán khấu trừ đã lập
--  cho tháng: phiếu kế toán Nợ 3332 / Có TK giá vốn (mặc định 632), ghi sổ ngày cuối tháng; sửa / xoá phiếu ở màn Thuế TTĐB.
-- =====================================================================

create table excise_deductions (
    id           serial primary key,
    company_id   int           not null references companies(id) on delete cascade,
    period_start date          not null,                                  -- ngày 01 của tháng kê khai
    amount       numeric(18,2) not null,
    account      varchar(20)   not null,                                  -- TK ghi Có (giảm giá vốn / chi phí)
    voucher_id   bigint references vouchers(id) on delete set null,
    created_by   int,
    created_at   timestamptz   not null default now(),
    unique (company_id, period_start)
);
