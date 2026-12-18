-- =====================================================================
-- 310_dms_field_sales: bán hàng hiện trường (DMS) đợt 1 — docs/DE_XUAT_DMS.md.
--   dms_settings       tuỳ chọn của đơn vị: khoảng cách cho phép khi vào điểm, chặn / cảnh báo, ảnh bắt buộc, giờ làm (ngoài giờ không lấy vị trí),
--                      TK tiền mặt của phiếu thu tại điểm bán, kho xuất mặc định, số ngày giao, thời hạn lưu vị trí / ảnh.
--   dms_areas          khu vực bán hàng dạng cây, người phụ trách (giám sát), mã thống kê khu vực.
--   dms_outlet_types   loại điểm bán (đơn vị tự khai); dms_reasons lý do không đặt hàng.
--   dms_outlets        điểm bán = khách hàng (partners) có thêm loại, kênh (mã thống kê), khu vực, toạ độ, giờ mở cửa, trạng thái.
--   dms_routes         tuyến: một nhân viên (tài khoản người dùng) + nhân viên bán hàng ghi trên đơn (đối tượng nhân viên); lịch sử đổi người.
--   dms_route_outlets  điểm bán của tuyến theo thứ trong tuần, tần suất (mỗi tuần / tuần lẻ / tuần chẵn / tuần thứ n trong tháng), thứ tự ghé.
--   dms_visits         lần ghé: vào / ra điểm (giờ, vị trí, khoảng cách), ngoài tuyến, ngoài vị trí, kết quả, lý do không đặt, đơn đặt.
--   dms_visit_stock    hàng còn trên kệ khi ghé; dms_visit_photos ảnh (tệp đính kèm) theo mã thao tác của điện thoại.
--   dms_collections    tiền thu tại điểm bán → phiếu thu nháp; thủ quỹ ghi sổ khi nhân viên nộp tiền.
--   dms_outlet_requests nhân viên đề xuất điểm bán mới / đổi toạ độ → người phụ trách khu vực duyệt.
-- =====================================================================

create table dms_settings (
    company_id      int primary key references companies(id) on delete cascade,
    checkin_radius_m int          not null default 200 check (checkin_radius_m between 10 and 5000),
    radius_block    boolean       not null default false,
    photo_required  boolean       not null default false,
    work_from       time          not null default '06:00',
    work_to         time          not null default '20:00',
    cash_account    varchar(20)   not null default '1111',
    warehouse_id    int references warehouses(id) on delete set null,
    delivery_days   int           not null default 1 check (delivery_days between 0 and 30),
    retention_days  int check (retention_days is null or retention_days between 30 and 3650),
    updated_by      int references users(id),
    updated_at      timestamptz   not null default now(),
    check (work_to > work_from)
);

create table dms_areas (
    id                 serial primary key,
    company_id         int          not null references companies(id) on delete cascade,
    code               varchar(30)  not null,
    name               varchar(200) not null,
    parent_id          int references dms_areas(id),
    supervisor_user_id int references users(id),
    stat_code_id       int references stat_codes(id) on delete set null,
    is_active          boolean      not null default true,
    unique (company_id, code),
    check (parent_id is null or parent_id <> id)
);

create table dms_outlet_types (
    id         serial primary key,
    company_id int          not null references companies(id) on delete cascade,
    code       varchar(30)  not null,
    name       varchar(200) not null,
    is_active  boolean      not null default true,
    unique (company_id, code)
);

create table dms_reasons (
    id         serial primary key,
    company_id int          not null references companies(id) on delete cascade,
    code       varchar(30)  not null,
    name       varchar(200) not null,
    is_active  boolean      not null default true,
    unique (company_id, code)
);

create table dms_outlets (
    partner_id      int primary key references partners(id) on delete cascade,
    company_id      int           not null references companies(id) on delete cascade,
    outlet_type_id  int references dms_outlet_types(id),
    channel_id      int references stat_codes(id) on delete set null,
    area_id         int references dms_areas(id),
    lat             numeric(9,6) check (lat between -90 and 90),
    lng             numeric(9,6) check (lng between -180 and 180),
    opening_hours   varchar(100),
    status          varchar(10)   not null default 'active' check (status in ('active', 'inactive')),
    created_by      int references users(id),
    created_at      timestamptz   not null default now(),
    check ((lat is null) = (lng is null))
);
create index ix_dms_outlets_company on dms_outlets (company_id, area_id);

create table dms_routes (
    id             serial primary key,
    company_id     int          not null references companies(id) on delete cascade,
    code           varchar(30)  not null,
    name           varchar(200) not null,
    area_id        int references dms_areas(id),
    user_id        int references users(id),
    salesperson_id int references partners(id),
    warehouse_id   int references warehouses(id) on delete set null,
    is_active      boolean      not null default true,
    unique (company_id, code)
);
create index ix_dms_routes_user on dms_routes (company_id, user_id) where is_active;

create table dms_route_history (
    id             serial primary key,
    route_id       int          not null references dms_routes(id) on delete cascade,
    user_id        int references users(id),
    salesperson_id int references partners(id),
    changed_by     int references users(id),
    changed_at     timestamptz  not null default now()
);
create index ix_dms_route_history on dms_route_history (route_id, changed_at);

create table dms_route_outlets (
    route_id   int          not null references dms_routes(id) on delete cascade,
    partner_id int          not null references partners(id) on delete cascade,
    weekday    smallint     not null check (weekday between 1 and 7),
    freq       varchar(6)   not null default 'w' check (freq in ('w', 'odd', 'even', 'm1', 'm2', 'm3', 'm4')),
    seq        int          not null default 0,
    primary key (route_id, partner_id, weekday)
);
create index ix_dms_route_outlets_partner on dms_route_outlets (partner_id);

create table dms_visits (
    id                bigserial primary key,
    company_id        int           not null references companies(id) on delete cascade,
    client_id         uuid          not null unique,
    user_id           int           not null references users(id),
    route_id          int references dms_routes(id) on delete set null,
    partner_id        int           not null references partners(id) on delete cascade,
    visit_date        date          not null,
    in_route          boolean       not null default false,
    off_hours         boolean       not null default false,
    checkin_at        timestamptz   not null,
    checkin_lat       numeric(9,6),
    checkin_lng       numeric(9,6),
    checkin_accuracy  int,
    distance_m        int,
    off_site          boolean       not null default false,
    first_location    boolean       not null default false,
    checkout_at       timestamptz,
    checkout_lat      numeric(9,6),
    checkout_lng      numeric(9,6),
    result            varchar(10) check (result in ('order', 'no_order')),
    reason_id         int references dms_reasons(id),
    note              varchar(500),
    order_id          int references orders(id) on delete set null,
    order_client_id   uuid unique,
    order_hold        varchar(500),
    created_at        timestamptz   not null default now(),
    check (checkout_at is null or checkout_at >= checkin_at)
);
create index ix_dms_visits_day on dms_visits (company_id, visit_date);
create index ix_dms_visits_partner on dms_visits (partner_id, visit_date);
create unique index ux_dms_visits_open on dms_visits (user_id) where checkout_at is null;
create index ix_dms_visits_order on dms_visits (order_id) where order_id is not null;

create table dms_visit_stock (
    visit_id bigint        not null references dms_visits(id) on delete cascade,
    item_id  int           not null references items(id),
    quantity numeric(18,3) not null check (quantity >= 0),
    primary key (visit_id, item_id)
);

create table dms_collections (
    id          serial primary key,
    company_id  int           not null references companies(id) on delete cascade,
    client_id   uuid          not null unique,
    visit_id    bigint        not null references dms_visits(id) on delete cascade,
    user_id     int           not null references users(id),
    partner_id  int           not null references partners(id),
    amount      numeric(18,2) not null check (amount > 0),
    note        varchar(300),
    voucher_id  bigint references vouchers(id) on delete set null,
    created_at  timestamptz   not null default now()
);
create index ix_dms_collections_user on dms_collections (company_id, user_id);
create index ix_dms_collections_voucher on dms_collections (voucher_id) where voucher_id is not null;

create table dms_outlet_requests (
    id              serial primary key,
    company_id      int           not null references companies(id) on delete cascade,
    client_id       uuid          not null unique,
    kind            varchar(10)   not null check (kind in ('new', 'coords')),
    user_id         int           not null references users(id),
    partner_id      int references partners(id) on delete cascade,
    name            varchar(250),
    owner_name      varchar(150),
    phone           varchar(50),
    address         text,
    tax_code        varchar(20),
    outlet_type_id  int references dms_outlet_types(id),
    area_id         int references dms_areas(id),
    route_id        int references dms_routes(id) on delete set null,
    weekday         smallint check (weekday between 1 and 7),
    lat             numeric(9,6),
    lng             numeric(9,6),
    note            varchar(500),
    status          varchar(10)   not null default 'pending' check (status in ('pending', 'approved', 'rejected')),
    decided_by      int references users(id),
    decided_at      timestamptz,
    decision_note   varchar(500),
    created_at      timestamptz   not null default now(),
    check (kind = 'new' and name is not null or kind = 'coords' and partner_id is not null and lat is not null and lng is not null)
);
create index ix_dms_outlet_requests on dms_outlet_requests (company_id, status);

-- Ảnh tại điểm bán, ảnh điểm bán mới: tệp đính kèm hiện có (nơi lưu, hạn mức, dọn tệp như chứng từ).
alter table attachments add column dms_visit_id bigint references dms_visits(id) on delete cascade;
alter table attachments add column dms_request_id int references dms_outlet_requests(id) on delete cascade;
alter table attachments drop constraint attachments_one_owner;
alter table attachments add constraint attachments_one_owner
    check (num_nonnulls(voucher_id, order_id, asset_id, loan_id, partner_id, cash_request_id, job_id, qc_inspection_id, close_task_id, bom_id, ncr_id,
                        dms_visit_id, dms_request_id) = 1);
create index ix_attachments_dms_visit on attachments (dms_visit_id) where dms_visit_id is not null;
create index ix_attachments_dms_request on attachments (dms_request_id) where dms_request_id is not null;

-- Ảnh gửi từ điện thoại theo mã thao tác (gửi lại khi mất mạng không lưu trùng).
create table dms_photos (
    client_id     uuid primary key,
    company_id    int    not null references companies(id) on delete cascade,
    attachment_id bigint not null references attachments(id) on delete cascade
);
