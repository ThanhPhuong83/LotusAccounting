-- =====================================================================
-- 264: Định mức thực tế sản phẩm xuất khẩu nộp hải quan (mẫu số 27 Phụ lục II, mẫu giấy 16/ĐMTT/GSQL — Điều 55, Điều 60 Thông tư 38/2015/TT-BTC, sửa bởi
-- Thông tư 121/2025/TT-BTC, hiệu lực 01/02/2026). Thuộc phân hệ "Hàng xuất khẩu, hải quan" (Domain/AppModules.cs).
--   * customs_items: bảng quy đổi mã nội bộ ↔ mã khai trên tờ khai hải quan, ĐVT hải quan, nguồn (nhập khẩu / mua trong nước / cả hai), vật tư không xây dựng được định mức.
--   * customs_norm_reports: bảng định mức theo kỳ. Nháp: tính lại từ lệnh sản xuất, phiếu kho mỗi lần mở, cộng số dở dang người dùng sửa (wip). Đã chốt: giữ ảnh chụp
--     (snapshot) để lưu hồ sơ, chứng từ sửa về sau không làm đổi số đã nộp.
-- =====================================================================

create table customs_items (
    item_id        int           primary key references items(id) on delete cascade,
    company_id     int           not null references companies(id) on delete cascade,
    customs_code   varchar(50),
    customs_name   varchar(300),
    customs_unit   varchar(20),
    unit_factor    numeric(18,6) not null default 1 check (unit_factor > 0),   -- 1 ĐVT kho = bao nhiêu ĐVT hải quan
    source         varchar(10)   check (source in ('import', 'domestic', 'mixed')),   -- null = tự nhận theo hoá đơn mua
    import_percent numeric(5,2)  check (import_percent > 0 and import_percent < 100),
    no_norm        boolean       not null default false
);
create index ix_customs_items_company on customs_items(company_id);

create table customs_norm_reports (
    id             serial primary key,
    company_id     int          not null references companies(id) on delete cascade,
    from_date      date         not null,
    to_date        date         not null,
    customs_office varchar(20),
    note           varchar(500),
    products       int[],                                    -- sản phẩm đưa vào bảng; null = gợi ý theo hoá đơn bán thuế suất 0%
    wip            jsonb        not null default '[]'::jsonb, -- [{product_id, material_id, quantity}] số dở dang người dùng nhập thay số ước tính
    status         varchar(10)  not null default 'draft' check (status in ('draft', 'final')),
    snapshot       jsonb,
    created_by     int,
    created_at     timestamptz  not null default now(),
    finalized_by   int,
    finalized_at   timestamptz,
    check (to_date >= from_date),
    check (status = 'draft' or snapshot is not null)
);
create index ix_customs_norm_reports_company on customs_norm_reports(company_id, to_date);

create trigger trg_change_log after insert or update or delete on customs_items for each row execute function erp_change_log('item_id', '', '');
create trigger trg_change_log after insert or update or delete on customs_norm_reports for each row execute function erp_change_log('id', '', '');
