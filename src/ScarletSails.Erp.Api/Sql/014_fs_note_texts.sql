-- =====================================================================
-- 014_fs_note_texts: phần thuyết minh bằng lời của thuyết minh BCTC (B09) do kế toán soạn,
-- lưu theo đơn vị × năm (năm của "Đến ngày") × phần (operation, period, standards, policies, other).
-- =====================================================================

create table fs_note_texts (
    company_id  int         not null references companies(id) on delete cascade,
    year        int         not null,
    part        text        not null,
    content     text        not null,
    updated_by  int,
    updated_at  timestamptz not null default now(),
    primary key (company_id, year, part)
);
