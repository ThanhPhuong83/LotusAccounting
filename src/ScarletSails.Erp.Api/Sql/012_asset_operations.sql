-- =====================================================================
-- 012_asset_operations: nghiệp vụ tài sản.
--  * Ghi tăng bằng chứng từ mua đã có (hoá đơn mua, phiếu chi… đã hạch toán Nợ TK nguyên giá): chỉ liên kết,
--    huỷ ghi tăng chỉ gỡ liên kết, không xoá chứng từ mua.
--  * Đánh giá lại tài sản (chứng từ hệ thống DL): nguyên giá, hao mòn mới; chênh lệch vào 412; khấu hao từ tháng
--    đánh giá lại = giá trị còn lại mới / số tháng còn lại.
--  * Điều chuyển bộ phận sử dụng: đổi bộ phận / TK chi phí / vụ việc từ một tháng; khấu hao tháng trước đó vẫn theo cũ.
-- =====================================================================

alter table fixed_assets add column increase_linked boolean not null default false;

create table asset_revaluations (
    id               bigserial primary key,
    asset_id         int           not null references fixed_assets(id) on delete cascade,
    month            date          not null,            -- ngày 01 của tháng bắt đầu áp dụng
    voucher_date     date          not null,
    old_cost         numeric(18,2) not null,
    old_months       int           not null,
    accumulated_at   numeric(18,2) not null,            -- luỹ kế khấu hao (đã trích + trước khi theo dõi) đến hết tháng trước
    book_accumulated numeric(18,2) not null,            -- luỹ kế trên sổ lúc đó (gồm các lần đánh giá lại trước)
    new_cost         numeric(18,2) not null,
    new_accumulated  numeric(18,2) not null,
    remaining_months int           not null check (remaining_months > 0),
    reason           text,
    voucher_id       bigint references vouchers(id) on delete set null,
    created_by       int,
    created_at       timestamptz   not null default now(),
    unique (asset_id, month)
);

create table asset_transfers (
    id                  bigserial primary key,
    asset_id            int          not null references fixed_assets(id) on delete cascade,
    month               date         not null,           -- ngày 01 của tháng bắt đầu áp dụng
    transfer_date       date         not null,
    old_department      varchar(150),
    old_expense_account varchar(20)  not null,
    old_job_id          int references jobs(id),
    new_department      varchar(150),
    new_expense_account varchar(20)  not null,
    new_job_id          int references jobs(id),
    reason              text,
    created_by          int,
    created_at          timestamptz  not null default now(),
    unique (asset_id, month)
);
