-- 175: Tờ khai 01/ĐKTĐ-HĐĐT theo mẫu Phụ lục III Thông tư 91/2026/TT-BTC + định dạng XML 2.1.1 (QĐ 1233/QĐ-CT Phần II mục I.1).
-- Người đại diện theo pháp luật (tên = signer; điện thoại, số định danh / hộ chiếu, quốc tịch — Phụ lục XIX, ngày sinh), hoá đơn không mã khởi tạo từ máy tính tiền,
-- mục 2a (địa bàn khó khăn, cơ quan xử lý tài sản công), tổ chức nước ngoài qua nền tảng, phương thức chuyển dữ liệu chọn nhiều (thêm 01/TH-DT, 01/TTGD),
-- danh sách tổ chức cung cấp dịch vụ / đơn vị truyền nhận.
alter table einvoice_registrations
    add column if not exists rep_phone             varchar(20),
    add column if not exists rep_id_no             varchar(12),
    add column if not exists rep_passport          varchar(20),
    add column if not exists rep_nationality_code  varchar(2)  not null default 'VN',
    add column if not exists rep_nationality       varchar(50) not null default 'Việt Nam',
    add column if not exists rep_birth_date        date,
    add column if not exists cash_register_no_code boolean     not null default false,
    add column if not exists hard_area             boolean     not null default false,
    add column if not exists public_asset_body     boolean     not null default false,
    add column if not exists foreign_platform      boolean     not null default false,
    add column if not exists data_modes            text[]      not null default '{}',
    add column if not exists providers             jsonb       not null default '[]'::jsonb,
    add column if not exists transmitters          jsonb       not null default '[]'::jsonb;

update einvoice_registrations set data_modes = array[data_mode] where data_mode is not null and data_modes = '{}';

alter table einvoice_registrations drop column if exists data_mode;

alter table einvoice_registrations
    add constraint einvoice_registrations_data_modes_check
        check (data_modes <@ array['full', 'revenue', 'summary', 'transactions']::text[]);
