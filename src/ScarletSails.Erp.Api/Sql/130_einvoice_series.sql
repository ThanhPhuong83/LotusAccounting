-- 130: nhiều mẫu số / ký hiệu hoá đơn điện tử cho một đơn vị (theo năm, theo loại: có mã / không mã, hoá đơn GTGT / bán hàng); một ký hiệu mặc định,
-- chọn ký hiệu khi phát hành. Hoá đơn vẫn lưu mẫu số / ký hiệu dạng chữ (einvoices.template_code, serial) — danh mục không ràng buộc khoá ngoại.
create table if not exists einvoice_series (
    id            serial primary key,
    company_id    int          not null references companies(id) on delete cascade,
    template_code varchar(10)  not null check (template_code in ('1', '2')),
    serial        varchar(10)  not null,
    name          varchar(200),
    is_default    boolean      not null default false,
    is_active     boolean      not null default true,
    note          varchar(500),
    created_at    timestamptz  not null default now(),
    unique (company_id, template_code, serial)
);
create unique index if not exists ux_einvoice_series_default on einvoice_series (company_id) where is_default;

-- Ký hiệu đang cấu hình → mặc định; ký hiệu đã dùng trên hoá đơn → có sẵn trong danh mục.
insert into einvoice_series (company_id, template_code, serial, is_default)
select company_id, template_code, serial, true from einvoice_settings where template_code in ('1', '2')
on conflict do nothing;
insert into einvoice_series (company_id, template_code, serial)
select distinct company_id, template_code, serial from einvoices where template_code in ('1', '2')
on conflict do nothing;
