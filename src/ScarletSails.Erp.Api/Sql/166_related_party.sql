-- =====================================================================
-- 166_related_party: giao dịch liên kết theo Nghị định 255/2026/NĐ-CP (ngày 30/06/2026, hiệu lực 01/07/2026, áp dụng từ kỳ tính thuế TNDN 2026;
-- thay Nghị định 132/2020/NĐ-CP và 20/2025/NĐ-CP).
--   Bên liên kết (Mục I Phụ lục I): danh mục riêng của đơn vị, hình thức quan hệ A–M (khoản 2 Điều 5), hiệu lực từ – đến, gắn một / nhiều đối tượng
--     (một đối tượng chỉ thuộc một bên liên kết) để gom giao dịch từ sổ cái.
--   Giao dịch liên kết (Mục III): giá trị ghi sổ tự gom theo đối tượng của bên liên kết + bảng ánh xạ TK → dòng của mẫu (đơn vị sửa được),
--     chỉnh tay từng dòng chứng từ (ghi lý do); giá trị theo hồ sơ xác định giá, phương pháp, thu hộ / chi hộ, APA do kế toán nhập.
--   Khống chế chi phí lãi vay (khoản 3 Điều 16): lãi vay thuần ≤ 30% × (lợi nhuận thuần + lãi vay thuần + khấu hao); phần vượt chuyển kỳ sau tối đa
--     5 năm kể từ năm tiếp sau năm phát sinh. Khế ước vay thuộc điểm c (ODA / vay ưu đãi Chính phủ cho vay lại, chương trình mục tiêu quốc gia,
--     dự án an sinh) đánh dấu riêng; đơn vị là tổ chức tín dụng / doanh nghiệp bảo hiểm không áp dụng.
--   Kê khai năm: chốt thì ghi các dòng điều chỉnh 03/TNDN (B4 lãi vay không được trừ, B6 điều chỉnh tăng theo giá giao dịch độc lập,
--     B11 lãi vay năm trước được trừ thêm) — nguồn 'rpt:<năm>:…', chỉ bỏ chốt mới xoá được.
-- Ngưỡng (doanh thu, giá trị giao dịch, tỷ suất theo lĩnh vực, 30%, 5 năm) là tham số của đơn vị, mặc định theo Nghị định 255/2026.
-- =====================================================================

create table if not exists rpt_parties (
    id                  serial primary key,
    company_id          int           not null references companies(id) on delete cascade,
    code                varchar(30)   not null,
    name                varchar(250)  not null,
    country             varchar(100)  not null default 'Việt Nam',
    tax_code            varchar(50),
    no_tax_code_reason  varchar(250),
    is_individual       boolean       not null default false,
    forms               text[]        not null default '{}',
    valid_from          date,
    valid_to            date,
    cit_rate            numeric(5,2)  check (cit_rate is null or (cit_rate >= 0 and cit_rate <= 100)),
    has_incentive       boolean       not null default false,
    note                varchar(500),
    is_active           boolean       not null default true,
    created_by          int references users(id) on delete set null,
    created_at          timestamptz   not null default now(),
    updated_by          int references users(id) on delete set null,
    updated_at          timestamptz,
    unique (company_id, code),
    constraint rpt_party_forms check (forms <@ array['a','b','c','d','đ','e','g','h','i','k','l','m']::text[] and cardinality(forms) > 0),
    constraint rpt_party_dates check (valid_to is null or valid_from is null or valid_to >= valid_from),
    constraint rpt_party_tax check (tax_code is not null or no_tax_code_reason is not null)
);

create table if not exists rpt_party_partners (
    company_id int not null references companies(id) on delete cascade,
    party_id   int not null references rpt_parties(id) on delete cascade,
    partner_id int not null references partners(id) on delete cascade,
    primary key (party_id, partner_id),
    unique (company_id, partner_id)
);

create table if not exists rpt_settings (
    company_id                int           primary key references companies(id) on delete cascade,
    is_credit_or_insurance    boolean       not null default false,
    interest_expense_accounts text[]        not null default '{}',
    interest_expense_contra   text[]        not null default '{335,341}',
    interest_income_accounts  text[]        not null default '{}',
    purchase_contra           text[]        not null default '{111,112,113,331,335,336,3388,341}',
    sale_contra               text[]        not null default '{111,112,113,131,136,1388}',
    cap_percent               numeric(5,2)  not null default 30 check (cap_percent > 0 and cap_percent <= 100),
    carry_years               int           not null default 5 check (carry_years between 1 and 20),
    ex2a_revenue              numeric(18,0) not null default 50000000000 check (ex2a_revenue > 0),
    ex2a_rpt                  numeric(18,0) not null default 30000000000 check (ex2a_rpt > 0),
    ex2c_revenue              numeric(18,0) not null default 500000000000 check (ex2c_revenue > 0),
    margin_distribution       numeric(5,2)  not null default 5,
    margin_production         numeric(5,2)  not null default 10,
    margin_processing         numeric(5,2)  not null default 15,
    map_seeded                boolean       not null default false,
    updated_by                int references users(id) on delete set null,
    updated_at                timestamptz   not null default now()
);

-- Ánh xạ TK → dòng Mục III. side = 'sale' (bán ra cho bên liên kết: Có TK doanh thu / thu nhập, Nợ 521 trừ đi),
-- 'purchase' (mua vào: Nợ TK hàng / tài sản / chi phí). category null = không tính. Tiền tố dài nhất thắng.
create table if not exists rpt_account_map (
    id         serial primary key,
    company_id int          not null references companies(id) on delete cascade,
    side       varchar(8)   not null check (side in ('sale', 'purchase')),
    prefix     varchar(20)  not null,
    category   varchar(6)   check (category is null or category in ('1.1', '1.2', '2.1', '2.2', '2.3', '2.4.1', '2.4.2', '2.5')),
    unique (company_id, side, prefix)
);

-- Chỉnh tay phân loại một dòng chứng từ (voucher_lines.id): sang dòng khác của mẫu hoặc không tính (category null).
create table if not exists rpt_line_overrides (
    company_id int          not null references companies(id) on delete cascade,
    line_id    bigint       not null,
    category   varchar(6)   check (category is null or category in ('1.1', '1.2', '2.1', '2.2', '2.3', '2.4.1', '2.4.2', '2.5')),
    reason     varchar(500) not null,
    created_by int references users(id) on delete set null,
    created_at timestamptz  not null default now(),
    primary key (company_id, line_id)
);

-- Kê khai năm.
create table if not exists rpt_declarations (
    id                 serial primary key,
    company_id         int           not null references companies(id) on delete cascade,
    year               int           not null check (year between 2026 and 2100),
    sector             varchar(12)   check (sector is null or sector in ('distribution', 'production', 'processing')),
    has_intangible     boolean       not null default false,
    company_incentive  boolean       not null default false,
    apa                boolean       not null default false,
    ex1                boolean       not null default false,
    ex2a               boolean       not null default false,
    ex2b               boolean       not null default false,
    ex2c               boolean       not null default false,
    include_b4         boolean       not null default true,
    include_b6         boolean       not null default true,
    include_b11        boolean       not null default true,
    profit_inputs      jsonb         not null default '{}',   -- Mục IV cột (3), (4), (5) do kế toán nhập: {"1": [c3, c4, c5], …}
    rates              jsonb         not null default '[]',   -- Mục IV dòng 17.x: [{label, hs, apa, actual}]
    status             varchar(9)    not null default 'draft' check (status in ('draft', 'confirmed')),
    confirmed_by       int references users(id) on delete set null,
    confirmed_at       timestamptz,
    snapshot           jsonb,                                  -- số liệu lúc chốt (đối chiếu khi sổ thay đổi sau chốt)
    disallowed         numeric(18,0) not null default 0,       -- 9.1.b lãi vay không được trừ của năm (chuyển kỳ sau)
    updated_by         int references users(id) on delete set null,
    updated_at         timestamptz   not null default now(),
    unique (company_id, year)
);

-- Mục III cột (4), (6), (8), (10), (12), (13) do kế toán nhập theo bên liên kết × dòng mẫu.
create table if not exists rpt_dossier_values (
    company_id      int           not null references companies(id) on delete cascade,
    year            int           not null,
    party_id        int           not null references rpt_parties(id) on delete cascade,
    category        varchar(6)    not null check (category in ('1.1', '1.2', '2.1', '2.2', '2.3', '2.4.1', '2.4.2', '2.5')),
    sale_arm        numeric(18,0),
    sale_method     varchar(6)    check (sale_method is null or sale_method in ('PP1', 'PP2-1', 'PP2-2', 'PP2-3', 'PP3')),
    purchase_arm    numeric(18,0),
    purchase_method varchar(6)    check (purchase_method is null or purchase_method in ('PP1', 'PP2-1', 'PP2-2', 'PP2-3', 'PP3')),
    collection      numeric(18,0),
    apa             boolean       not null default false,
    primary key (company_id, year, party_id, category)
);

-- Lãi vay không được trừ của các năm trước khi lập kê khai trên phần mềm (năm phát sinh < năm chốt đầu tiên).
create table if not exists rpt_interest_opening (
    company_id  int           not null references companies(id) on delete cascade,
    origin_year int           not null check (origin_year between 2000 and 2100),
    amount      numeric(18,0) not null check (amount > 0),
    note        varchar(250),
    primary key (company_id, origin_year)
);

-- Phần lãi vay năm trước được trừ thêm trong năm chốt (theo năm phát sinh) — ghi khi chốt, xoá khi bỏ chốt.
create table if not exists rpt_interest_usage (
    company_id  int           not null references companies(id) on delete cascade,
    year        int           not null,
    origin_year int           not null,
    amount      numeric(18,0) not null check (amount > 0),
    primary key (company_id, year, origin_year)
);

-- Khế ước vay không áp dụng khống chế lãi vay (điểm c khoản 3 Điều 16).
alter table loan_contracts add column if not exists cap_exempt varchar(20)
    check (cap_exempt is null or cap_exempt in ('oda', 'national_program', 'social_project'));

-- 03/TNDN: chỉ tiêu B6 (điều chỉnh tăng lợi nhuận do xác định giá thị trường đối với giao dịch liên kết).
alter table cit_adjustments drop constraint if exists cit_adjustments_kind_check;
alter table cit_adjustments add constraint cit_adjustments_kind_check
    check (kind in ('nondeductible','add_revenue','add_other','nontaxable','less_other','exempt','loss','rpt_adjust'));
