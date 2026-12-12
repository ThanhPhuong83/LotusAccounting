-- 155: đánh giá nhà cung cấp theo kỳ. Điểm tính lại mỗi lần từ chứng từ (màn Đánh giá nhà cung cấp); "Lưu kết quả kỳ" chụp điểm vào bảng này
-- (mỗi nhà cung cấp × kỳ một dòng, lưu lại cùng kỳ thì thay) để xem lịch sử và hiện xếp hạng gần nhất ở so sánh báo giá nhà cung cấp.
create table if not exists supplier_evaluations (
    id            bigserial primary key,
    company_id    int not null references companies(id) on delete cascade,
    partner_id    int not null references partners(id) on delete cascade,
    period_from   date not null,
    period_to     date not null,
    price_score   numeric(5,1),
    time_score    numeric(5,1),
    qty_score     numeric(5,1),
    quality_score numeric(5,1),
    total_score   numeric(5,1) not null,
    grade         char(1) not null check (grade in ('A', 'B', 'C', 'D')),
    w_price       int not null,
    w_time        int not null,
    w_qty         int not null,
    w_quality     int not null,
    grace_days    int not null default 0,
    note          varchar(500),
    created_by    int references users(id) on delete set null,
    created_at    timestamptz not null default now(),
    unique (company_id, partner_id, period_from, period_to),
    check (period_from <= period_to)
);
create index if not exists ix_supplier_evaluations_latest on supplier_evaluations (company_id, partner_id, period_to desc);
