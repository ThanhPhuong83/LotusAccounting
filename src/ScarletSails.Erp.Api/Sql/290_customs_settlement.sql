-- =====================================================================
-- 290: Báo cáo quyết toán nhập - xuất - tồn nguyên liệu, vật tư nhập khẩu (mẫu số 25) và sản phẩm xuất khẩu (mẫu số 26) Phụ lục II — Điều 60 Thông tư 38/2015/TT-BTC
-- sửa bởi khoản 32 Điều 1 Thông tư 121/2025/TT-BTC (hiệu lực 01/02/2026): theo năm tài chính, theo từng loại hình gia công / sản xuất xuất khẩu, theo mã đã khai trên tờ khai.
--   * vouchers.customs_type: mã loại hình trên tờ khai hải quan của chứng từ (E31 nhập NL sản xuất xuất khẩu, E62 xuất sản phẩm SXXK, A31 hàng xuất bị trả lại, B13 / E54 tái xuất…).
--     Số, ngày tờ khai (customs_no, customs_date — 058) dùng được cả cho hoá đơn bán xuất khẩu, hàng bán bị trả lại, trả lại hàng mua, phiếu xuất.
--   * toll_orders.customs_type: đơn nhận gia công theo hợp đồng với thương nhân nước ngoài (E21) — sổ hàng của khách (271) là số liệu báo cáo quyết toán loại hình gia công.
--   * customs_settlements: báo cáo quyết toán theo kỳ và loại hình. Nháp tính lại theo sổ mỗi lần mở; openings: tồn đầu kỳ người dùng nhập (lần đầu báo cáo, chốt tồn với hải quan);
--     đã chốt giữ ảnh chụp, kỳ sau lấy tồn cuối kỳ của bản chốt liền trước làm tồn đầu kỳ.
-- =====================================================================

alter table vouchers add column customs_type varchar(3) check (customs_type ~ '^[A-Z][0-9]{2}$');
create index ix_vouchers_customs_type on vouchers (company_id, customs_type) where customs_type is not null;

alter table toll_orders add column customs_type varchar(3) check (customs_type ~ '^[A-Z][0-9]{2}$');

create table customs_settlements (
    id             serial primary key,
    company_id     int          not null references companies(id) on delete cascade,
    kind           varchar(4)   not null check (kind in ('gc', 'sxxk')),
    from_date      date         not null,
    to_date        date         not null,
    customs_office varchar(20),
    note           varchar(500),
    openings       jsonb        not null default '[]'::jsonb,   -- [{part: 'm' | 'p', item_id, quantity}] tồn đầu kỳ nhập tay, theo ĐVT kho
    status         varchar(10)  not null default 'draft' check (status in ('draft', 'final')),
    snapshot       jsonb,
    created_by     int,
    created_at     timestamptz  not null default now(),
    finalized_by   int,
    finalized_at   timestamptz,
    check (to_date >= from_date),
    check (status = 'draft' or snapshot is not null)
);
create index ix_customs_settlements_company on customs_settlements (company_id, kind, to_date);

create trigger trg_change_log after insert or update or delete on customs_settlements for each row execute function erp_change_log('id', '', '');
