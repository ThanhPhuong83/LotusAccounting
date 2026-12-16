-- 249: thuế GTGT đầu vào dùng chung khi kỳ khai không có doanh thu. Khoản 2 Điều 23 Nghị định 181/2025/NĐ-CP chỉ có tỷ lệ theo doanh thu của kỳ; giai đoạn đầu tư
-- chưa có doanh thu thì tạm khấu trừ theo tỷ lệ của phương án sản xuất, kinh doanh. Phần mềm không tự chọn tỷ lệ: kế toán ghi tỷ lệ kèm căn cứ.
create table vat_shared_ratios (
    company_id  int          not null references companies(id) on delete cascade,
    period_from date         not null,
    period_to   date         not null,
    percent     numeric(5,2) not null check (percent between 0 and 100),
    basis       varchar(500) not null check (btrim(basis) <> ''),
    updated_by  int,
    updated_at  timestamptz  not null default now(),
    primary key (company_id, period_from, period_to)
);
