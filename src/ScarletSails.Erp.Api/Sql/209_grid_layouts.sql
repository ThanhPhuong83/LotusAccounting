-- 209: Cấu hình cột bảng lưới theo đơn vị. Quản trị đặt cho từng bảng (khoá = storageKey của lưới trên web): ẩn cột, thứ tự, tên cột riêng,
-- độ rộng mặc định, số cột khoá mặc định. Mọi người dùng của đơn vị thấy theo cấu hình này; độ rộng / khoá cột người dùng tự kéo trên máy vẫn ưu tiên.
create table grid_layouts (
    company_id  int           not null references companies(id) on delete cascade,
    grid_key    varchar(100)  not null,
    hidden      text[]        not null default '{}',
    col_order   text[]        not null default '{}',
    titles      jsonb         not null default '{}',
    widths      jsonb         not null default '{}',
    frozen      int           check (frozen between 0 and 10),
    updated_by  int references users(id) on delete set null,
    updated_at  timestamptz   not null default now(),
    primary key (company_id, grid_key)
);

create trigger trg_change_log after insert or update or delete on grid_layouts
    for each row execute function erp_change_log('company_id,grid_key', '', '');
