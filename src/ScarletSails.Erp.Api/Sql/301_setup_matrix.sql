-- =====================================================================
-- 301_setup_matrix: thời gian chuẩn bị phụ thuộc thứ tự (đổi khuôn / đổi màu / đổi cỡ).
--   setup_groups: nhóm chuẩn bị của đơn vị (một khuôn, một màu, một cỡ...). Công đoạn quy trình (routing_operations) và công đoạn lệnh
--   (production_order_operations, chụp từ quy trình) gắn một nhóm.
--   setup_matrix: giờ chuẩn bị khi máy đổi từ nhóm A sang nhóm B — riêng một trung tâm hoặc mọi trung tâm (work_center_id trống),
--   từ một nhóm hoặc từ bất kỳ nhóm nào (from_group_id trống). Không có dòng khớp: cùng nhóm = 0 giờ, khác nhóm = giờ chuẩn bị của quy trình.
--   Xếp giờ, ca ghi giờ chuẩn bị đã dùng (shift_setup_hours) và nhóm của việc chạy liền trước trên máy (shift_setup_from).
-- =====================================================================
create table setup_groups (
    id          serial primary key,
    company_id  int          not null references companies(id) on delete cascade,
    code        varchar(30)  not null,
    name        varchar(200) not null,
    note        varchar(300),
    is_active   boolean      not null default true,
    created_at  timestamptz  not null default now()
);
create unique index setup_groups_code on setup_groups(company_id, lower(code));

create table setup_matrix (
    id              serial primary key,
    company_id      int           not null references companies(id) on delete cascade,
    work_center_id  int           references work_centers(id) on delete cascade,
    from_group_id   int           references setup_groups(id) on delete cascade,
    to_group_id     int           not null references setup_groups(id) on delete cascade,
    hours           numeric(10,3) not null check (hours >= 0 and hours <= 1000),
    note            varchar(200)
);
create unique index setup_matrix_pair on setup_matrix(company_id, coalesce(work_center_id, 0), coalesce(from_group_id, 0), to_group_id);

alter table routing_operations add column setup_group_id int references setup_groups(id) on delete set null;
alter table production_order_operations add column setup_group_id int references setup_groups(id) on delete set null,
    add column shift_setup_hours numeric(10,3),
    add column shift_setup_from int references setup_groups(id) on delete set null;
