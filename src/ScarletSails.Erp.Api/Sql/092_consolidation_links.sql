-- =====================================================================
-- 092_consolidation_links: quan hệ công ty mẹ – công ty con cho báo cáo hợp nhất đầy đủ (C7) — tỷ lệ sở hữu, ngày mua (nắm quyền kiểm soát),
-- giá phí khoản đầu tư (trống = số dư TK 221 của công ty mẹ với công ty con), vốn chủ sở hữu công ty con tại ngày mua (trống = theo sổ công ty con),
-- số năm phân bổ lợi thế thương mại (tối đa 10). Mỗi công ty con một công ty mẹ.
-- =====================================================================

create table consolidation_links (
    id                    serial primary key,
    parent_company_id     int           not null references companies(id) on delete cascade,
    subsidiary_company_id int           not null references companies(id) on delete cascade,
    ownership_percent     numeric(7,4)  not null check (ownership_percent > 0 and ownership_percent <= 100),
    acquisition_date      date          not null,
    investment_cost       numeric(18,2) check (investment_cost >= 0),
    equity_at_acquisition numeric(18,2),
    goodwill_years        int           not null default 10 check (goodwill_years between 1 and 10),
    note                  text,
    updated_by            int,
    updated_at            timestamptz   not null default now(),
    unique (subsidiary_company_id),
    check (parent_company_id <> subsidiary_company_id)
);
