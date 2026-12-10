-- 085: Định mức nguyên vật liệu theo thời kỳ. Đổi định mức có "Áp dụng từ ngày": định mức cũ chuyển sang item_bom_history (hiệu lực đến ngày trước đó),
-- định mức mới lưu ngày bắt đầu (item_boms.valid_from; null = từ đầu). Khấu trừ TTĐB nguyên liệu (074) lấy định mức có hiệu lực tại ngày bán —
-- đổi định mức không làm số các tháng trước tính lại khác. Lưu không có ngày = sửa định mức đang dùng (như trước).
alter table item_boms add column valid_from date;

create table item_bom_history (
    id          serial primary key,
    company_id  int           not null references companies(id) on delete cascade,
    product_id  int           not null references items(id) on delete cascade,
    material_id int           not null references items(id),
    quantity    numeric(18,6) not null,
    loss_rate   numeric(9,4)  not null default 0,
    note        text,
    valid_from  date,                       -- null = từ đầu
    valid_to    date          not null,
    archived_by int,
    archived_at timestamptz   not null default now()
);
create index ix_item_bom_history_product on item_bom_history (company_id, product_id, valid_to);
