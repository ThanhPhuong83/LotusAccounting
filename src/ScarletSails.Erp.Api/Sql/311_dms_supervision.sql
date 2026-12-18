-- =====================================================================
-- 311_dms_supervision: bán hàng hiện trường (DMS) đợt 2, phần giám sát — docs/DE_XUAT_DMS.md.
--   dms_coach_criteria   tiêu chí chấm khi giám sát đi cùng tuyến (điểm tối đa từng tiêu chí).
--   dms_coachings        phiếu ghé cùng: giám sát, nhân viên được chấm, tuyến, ngày, số điểm ghé cùng, ghi chú; dms_coaching_scores điểm từng tiêu chí.
--   dms_focus_items      mặt hàng trọng điểm (độ phủ: số điểm bán có mua mặt hàng trọng điểm trong kỳ).
--   dms_targets          chỉ tiêu tháng của nhân viên (tài khoản): số điểm có mua, số điểm mua hàng trọng điểm
--                        (chỉ tiêu doanh số dùng chỉ tiêu đang có ở 230 — theo nhân viên bán hàng của tuyến).
--   dms_surveys          mẫu khảo sát gán cho loại điểm bán / khu vực (và khu vực con), thời gian, mỗi điểm một lần hoặc mỗi lần ghé;
--                        dms_survey_questions câu hỏi (chọn một / nhiều, số, giá, chữ, ảnh);
--                        dms_survey_responses / dms_survey_answers câu trả lời theo lần ghé (ảnh = ảnh của lần ghé).
--   dms_returns          đề nghị trả hàng tại điểm bán (mặt hàng, số lượng, lô, lý do; ảnh = ảnh của lần ghé)
--                        → văn phòng lập phiếu hàng bán bị trả lại rồi gắn phiếu, hoặc từ chối; dms_return_lines dòng hàng.
-- =====================================================================

create table dms_coach_criteria (
    id         serial primary key,
    company_id int          not null references companies(id) on delete cascade,
    code       varchar(30)  not null,
    name       varchar(200) not null,
    max_score  int          not null default 10 check (max_score between 1 and 100),
    is_active  boolean      not null default true,
    unique (company_id, code)
);

create table dms_coachings (
    id            serial primary key,
    company_id    int           not null references companies(id) on delete cascade,
    coach_date    date          not null,
    supervisor_id int           not null references users(id),
    user_id       int           not null references users(id),
    route_id      int references dms_routes(id) on delete set null,
    outlets       int           not null default 0 check (outlets between 0 and 200),
    total_score   int           not null default 0,
    max_total     int           not null default 0,
    note          varchar(1000),
    created_at    timestamptz   not null default now(),
    updated_at    timestamptz   not null default now()
);
create index ix_dms_coachings on dms_coachings (company_id, coach_date);

create table dms_coaching_scores (
    coaching_id  int          not null references dms_coachings(id) on delete cascade,
    criterion_id int          not null references dms_coach_criteria(id),
    score        int          not null check (score >= 0),
    note         varchar(300),
    primary key (coaching_id, criterion_id)
);

create table dms_focus_items (
    company_id int not null references companies(id) on delete cascade,
    item_id    int not null references items(id) on delete cascade,
    primary key (company_id, item_id)
);

create table dms_targets (
    id            serial primary key,
    company_id    int  not null references companies(id) on delete cascade,
    year          int  not null check (year between 2000 and 2100),
    month         int  not null check (month between 1 and 12),
    user_id       int  not null references users(id),
    outlets       int check (outlets is null or outlets > 0),
    focus_outlets int check (focus_outlets is null or focus_outlets > 0),
    updated_by    int references users(id),
    updated_at    timestamptz not null default now(),
    unique (company_id, year, month, user_id)
);

create table dms_surveys (
    id             serial primary key,
    company_id     int          not null references companies(id) on delete cascade,
    code           varchar(30)  not null,
    name           varchar(200) not null,
    valid_from     date         not null,
    valid_to       date         not null,
    outlet_type_id int references dms_outlet_types(id),
    area_id        int references dms_areas(id),
    once           boolean      not null default true,
    is_active      boolean      not null default true,
    note           varchar(500),
    created_by     int references users(id),
    created_at     timestamptz  not null default now(),
    unique (company_id, code),
    check (valid_to >= valid_from)
);

create table dms_survey_questions (
    id        serial primary key,
    survey_id int          not null references dms_surveys(id) on delete cascade,
    seq       int          not null,
    text      varchar(300) not null,
    kind      varchar(10)  not null check (kind in ('choice', 'multi', 'number', 'price', 'text', 'photo')),
    options   varchar(2000),
    required  boolean      not null default false,
    check (kind not in ('choice', 'multi') or options is not null)
);
create index ix_dms_survey_questions on dms_survey_questions (survey_id, seq);

create table dms_survey_responses (
    id         serial primary key,
    company_id int          not null references companies(id) on delete cascade,
    client_id  uuid         not null unique,
    survey_id  int          not null references dms_surveys(id),
    visit_id   bigint       not null references dms_visits(id) on delete cascade,
    user_id    int          not null references users(id),
    partner_id int          not null references partners(id) on delete cascade,
    created_at timestamptz  not null default now()
);
create index ix_dms_survey_responses on dms_survey_responses (survey_id, partner_id);

create table dms_survey_answers (
    response_id   int           not null references dms_survey_responses(id) on delete cascade,
    question_id   int           not null references dms_survey_questions(id),
    value_text    varchar(1000),
    value_num     numeric(18,3),
    attachment_id bigint references attachments(id) on delete set null,
    primary key (response_id, question_id)
);

create table dms_returns (
    id             serial primary key,
    company_id     int          not null references companies(id) on delete cascade,
    client_id      uuid         not null unique,
    visit_id       bigint       not null references dms_visits(id) on delete cascade,
    user_id        int          not null references users(id),
    partner_id     int          not null references partners(id) on delete cascade,
    note           varchar(500),
    status         varchar(10)  not null default 'pending' check (status in ('pending', 'done', 'rejected')),
    voucher_id     bigint references vouchers(id) on delete set null,
    decided_by     int references users(id),
    decided_at     timestamptz,
    decision_note  varchar(500),
    created_at     timestamptz  not null default now()
);
create index ix_dms_returns on dms_returns (company_id, status);

create table dms_return_lines (
    return_id int           not null references dms_returns(id) on delete cascade,
    line_no   int           not null,
    item_id   int           not null references items(id),
    quantity  numeric(18,3) not null check (quantity > 0),
    lot_no    varchar(50),
    reason    varchar(200),
    primary key (return_id, line_no)
);
