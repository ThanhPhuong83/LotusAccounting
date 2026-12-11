-- 112: thuế nhà thầu nước ngoài theo loại tiền của hợp đồng — số tiền nguyên tệ, tỷ giá; chứng từ NT lập bằng loại tiền đó (phải trả nhà thầu 331 theo
-- nguyên tệ, đánh giá lại cuối kỳ được), doanh thu tính thuế và thuế tính trên VNĐ quy đổi (các cột VNĐ có sẵn giữ nguyên ý nghĩa).
alter table contractor_taxes add column if not exists currency      varchar(3)    not null default 'VND';
alter table contractor_taxes add column if not exists exchange_rate numeric(18,4) not null default 1 check (exchange_rate > 0);
alter table contractor_taxes add column if not exists amount_fc     numeric(18,2);
alter table contractor_taxes add column if not exists net_payable_fc numeric(18,2);
