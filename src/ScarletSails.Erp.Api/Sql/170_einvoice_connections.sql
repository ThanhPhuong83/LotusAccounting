-- 170: kết nối nhiều nhà cung cấp hoá đơn điện tử cho một đơn vị. Mỗi kết nối: nhà cung cấp, môi trường, địa chỉ API, tài khoản,
-- TÊN biến môi trường chứa mật khẩu (không lưu mật khẩu), MST đơn vị / chi nhánh khai với nhà cung cấp. Một kết nối mặc định;
-- mỗi ký hiệu hoá đơn chọn được kết nối riêng (trống = mặc định) + mã mẫu / loại hoá đơn trên hệ thống nhà cung cấp.
-- Hoá đơn lưu kết nối đã dùng, mã giao dịch (chống lập trùng khi gửi lại), số / thời điểm lập theo hệ thống nhà cung cấp,
-- văn bản thoả thuận thay thế / điều chỉnh / huỷ, và bản XML có chữ ký lấy về từ nhà cung cấp.
create table if not exists einvoice_connections (
    id                serial primary key,
    company_id        int          not null references companies(id) on delete cascade,
    name              varchar(100) not null,
    provider          varchar(30)  not null,
    environment       varchar(10)  not null default 'test' check (environment in ('test', 'production')),
    api_url           varchar(300),
    username          varchar(150),
    secret_env        varchar(100),
    supplier_tax_code varchar(20),
    timeout_seconds   int          not null default 90 check (timeout_seconds between 10 and 600),
    is_default        boolean      not null default false,
    is_active         boolean      not null default true,
    note              varchar(500),
    created_by        int,
    created_at        timestamptz  not null default now(),
    updated_by        int,
    updated_at        timestamptz  not null default now(),
    unique (company_id, name)
);
create unique index if not exists ux_einvoice_connections_default on einvoice_connections (company_id) where is_default;

-- Cấu hình cũ (một nhà cung cấp / đơn vị) → kết nối mặc định.
insert into einvoice_connections (company_id, name, provider, environment, api_url, username, secret_env, is_default, created_by)
select company_id, 'Mặc định', provider, environment, api_url, username, secret_env, true, updated_by
from einvoice_settings
on conflict do nothing;

alter table einvoice_series add column if not exists connection_id int references einvoice_connections(id);   -- NO ACTION: xoá đơn vị (dây chuyền) không vướng thứ tự
alter table einvoice_series add column if not exists provider_template varchar(30);
alter table einvoice_series add column if not exists provider_invoice_type varchar(10);

alter table einvoices add column if not exists connection_id int references einvoice_connections(id);   -- NO ACTION: xoá đơn vị (dây chuyền) không vướng thứ tự
alter table einvoices add column if not exists transaction_uuid varchar(60);
alter table einvoices add column if not exists provider_invoice_no varchar(40);
alter table einvoices add column if not exists provider_template varchar(30);
alter table einvoices add column if not exists provider_issued_at timestamptz;
alter table einvoices add column if not exists supplier_tax_code varchar(20);
alter table einvoices add column if not exists agreement_desc varchar(255);
alter table einvoices add column if not exists agreement_date date;
alter table einvoices add column if not exists provider_xml text;               -- XML có chữ ký số / mã CQT lấy về từ nhà cung cấp (bản lưu trữ)
create unique index if not exists ux_einvoices_transaction on einvoices (transaction_uuid) where transaction_uuid is not null;

-- Hoá đơn đã có trước 170: gắn kết nối mặc định cùng nhà cung cấp (để tra cứu / huỷ đúng kết nối).
update einvoices e set connection_id = c.id
from einvoice_connections c
where c.company_id = e.company_id and c.is_default and c.provider = e.provider and e.connection_id is null;
