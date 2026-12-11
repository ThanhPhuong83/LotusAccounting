-- 122: theo dõi công cụ dụng cụ theo số lượng — điều chuyển / ghi giảm một phần số lượng bằng cách tách thành CCDC mới.
-- Tách sau tháng bắt đầu phân bổ: CCDC gốc và CCDC tách mỗi bên có một dòng asset_revaluations (split_asset_id = CCDC tách) từ tháng tách,
-- chia giá trị, số đã phân bổ theo tỷ lệ số lượng, cùng số kỳ còn lại. Tách trong tháng bắt đầu (chưa phân bổ): chia thẳng giá trị, không có dòng đó.
alter table fixed_assets add column if not exists quantity numeric(18,3) not null default 1 check (quantity > 0);
alter table fixed_assets add column if not exists unit varchar(30);
alter table fixed_assets add column if not exists split_from_id int references fixed_assets(id);
alter table fixed_assets add column if not exists split_date date;
create index if not exists ix_fixed_assets_split_from on fixed_assets (split_from_id) where split_from_id is not null;

alter table asset_revaluations add column if not exists split_asset_id int references fixed_assets(id);
-- Nhiều lần tách trong cùng một tháng: các dòng cùng tháng xếp theo id.
alter table asset_revaluations drop constraint if exists asset_revaluations_asset_id_month_key;
create index if not exists ix_asset_revaluations_asset on asset_revaluations (asset_id, month, id);

-- Kiểm kê theo số lượng: số lượng trên sổ lúc lập biên bản, số lượng thực tế đếm được.
alter table asset_count_lines add column if not exists book_quantity numeric(18,3);
alter table asset_count_lines add column if not exists actual_quantity numeric(18,3) check (actual_quantity >= 0);
