-- =====================================================================
-- 098_consolidation_link_changes: thay đổi tỷ lệ sở hữu công ty con mà vẫn kiểm soát (mua thêm / bán bớt) — ngày, tỷ lệ sau thay đổi, số tiền
-- mua thêm / thu về. Hợp nhất: chênh lệch so với phần tài sản thuần ghi vào LNST chưa phân phối (không tạo thêm lợi thế thương mại); lãi / lỗ công ty
-- mẹ ghi trên sổ riêng khi bán bớt loại khỏi kết quả kinh doanh hợp nhất.
-- =====================================================================

create table consolidation_link_changes (
    id                serial primary key,
    link_id           int           not null references consolidation_links(id) on delete cascade,
    change_date       date          not null,
    ownership_percent numeric(7,4)  not null check (ownership_percent > 0 and ownership_percent <= 100),
    consideration     numeric(18,2) not null default 0 check (consideration >= 0),
    note              text,
    unique (link_id, change_date)
);
