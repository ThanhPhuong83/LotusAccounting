-- =====================================================================
-- 312_dms_display_promotions: bán hàng hiện trường đợt 2 (phần sau).
-- 1) Khuyến mại theo kênh (mã thống kê), khu vực bán hàng (và khu vực con), loại điểm bán; ngân sách chương trình (tiền giảm / số hàng tặng — hết thì
--    không áp nữa); số, ngày thông báo / đăng ký khuyến mại; mặt hàng không được khuyến mại (NĐ 81/2018 Điều 5 sửa bởi NĐ 239/2026: rượu, thuốc lá,
--    sữa thay thế sữa mẹ, thuốc kê đơn…) — không khai chương trình cho mặt hàng đó, không áp, không dùng làm hàng tặng.
-- 2) Chương trình trưng bày: mức trưng bày (số mặt kệ, vị trí, hàng bắt buộc, thưởng mỗi tháng), đăng ký điểm bán, lần chụp trưng bày khi ghé
--    (ảnh của lần ghé) → giám sát chấm đạt / không đạt, thưởng theo tháng: trừ vào hoá đơn bán kế tiếp (chứng từ giảm giá gắn hoá đơn, như chiết khấu
--    theo doanh số trừ trên hoá đơn) hoặc tặng hàng (đơn bán nháp, hàng giá 0). Không trả tiền mặt.
-- 3) Bảng giá bán theo kênh / khu vực (gồm khu vực con) / loại điểm bán: ưu tiên bảng giá riêng của khách → bảng giá theo đối tượng
--    (khớp nhiều điều kiện hơn trước) → bảng giá chung.
-- Kênh / khu vực / loại điểm bán đang dùng ở chương trình hoặc bảng giá thì không xoá được (khoá ngoại chặn) — xoá mà để trống thì chương trình
-- tự áp cho mọi khách.
-- =====================================================================

alter table items add column no_promotion boolean not null default false;

alter table price_lists
    add column channel_id      int references stat_codes(id),
    add column area_id         int references dms_areas(id),
    add column outlet_type_id  int references dms_outlet_types(id);

alter table promotions
    add column channel_id      int references stat_codes(id),
    add column area_id         int references dms_areas(id),
    add column outlet_type_id  int references dms_outlet_types(id),
    add column budget_amount   numeric(18,2) check (budget_amount > 0),
    add column budget_gift_qty numeric(18,3) check (budget_gift_qty > 0),
    add column notice_no       varchar(50),
    add column notice_date     date;

create table dms_display_programs (
    id                serial primary key,
    company_id        int          not null references companies(id) on delete cascade,
    code              varchar(30)  not null,
    name              varchar(200) not null,
    valid_from        date         not null,
    valid_to          date         not null,
    outlet_type_id    int references dms_outlet_types(id),
    area_id           int references dms_areas(id),
    reward_kind       varchar(10)  not null check (reward_kind in ('allowance', 'gift')),
    allowance_account varchar(20),
    min_passes        int          not null default 1 check (min_passes between 1 and 31),
    note              varchar(1000),
    is_active         boolean      not null default true,
    created_by        int references users(id),
    created_at        timestamptz  not null default now(),
    unique (company_id, code),
    check (valid_to >= valid_from)
);

create table dms_display_levels (
    id            serial primary key,
    program_id    int           not null references dms_display_programs(id) on delete cascade,
    seq           int           not null,
    name          varchar(200)  not null,
    facings       int           not null check (facings between 1 and 1000),
    position      varchar(200),
    reward_amount numeric(18,2) check (reward_amount > 0),
    gift_item_id  int references items(id),
    gift_qty      numeric(18,3) check (gift_qty > 0)
);
create index ix_dms_display_levels on dms_display_levels (program_id);

create table dms_display_level_items (
    level_id int not null references dms_display_levels(id) on delete cascade,
    item_id  int not null references items(id) on delete cascade,
    primary key (level_id, item_id)
);

create table dms_display_regs (
    id          serial primary key,
    company_id  int          not null references companies(id) on delete cascade,
    program_id  int          not null references dms_display_programs(id) on delete cascade,
    level_id    int          not null references dms_display_levels(id),
    partner_id  int          not null references partners(id) on delete cascade,
    from_date   date         not null,
    to_date     date,
    note        varchar(500),
    created_by  int references users(id),
    created_at  timestamptz  not null default now(),
    check (to_date is null or to_date >= from_date)
);
create index ix_dms_display_regs on dms_display_regs (company_id, partner_id);

create table dms_display_checks (
    id            bigserial primary key,
    company_id    int          not null references companies(id) on delete cascade,
    client_id     uuid         not null unique,
    reg_id        int          not null references dms_display_regs(id) on delete cascade,
    visit_id      bigint       not null references dms_visits(id) on delete cascade,
    user_id       int          not null references users(id),
    facings       int          not null check (facings between 0 and 1000),
    missing_items varchar(1000),
    note          varchar(500),
    photos        int          not null default 0,
    result        varchar(10)  not null default 'pending' check (result in ('pending', 'pass', 'fail')),
    reviewed_by   int references users(id),
    reviewed_at   timestamptz,
    review_note   varchar(500),
    created_at    timestamptz  not null default now()
);
create index ix_dms_display_checks on dms_display_checks (company_id, result);
create index ix_dms_display_checks_reg on dms_display_checks (reg_id);

create table dms_display_rewards (
    id           serial primary key,
    company_id   int           not null references companies(id) on delete cascade,
    reg_id       int           not null references dms_display_regs(id),
    year         int           not null,
    month        int           not null check (month between 1 and 12),
    passes       int           not null,
    amount       numeric(18,2),
    gift_item_id int references items(id),
    gift_qty     numeric(18,3),
    invoice_id   bigint references vouchers(id),
    voucher_id   bigint references vouchers(id) on delete set null,
    order_id     int references orders(id) on delete set null,
    note         varchar(500),
    created_by   int references users(id),
    created_at   timestamptz   not null default now(),
    unique (reg_id, year, month)
);
create index ix_dms_display_rewards_voucher on dms_display_rewards (voucher_id) where voucher_id is not null;
