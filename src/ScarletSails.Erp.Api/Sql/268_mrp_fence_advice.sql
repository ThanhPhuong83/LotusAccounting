-- =====================================================================
-- 268_mrp_fence_advice: giữ kế hoạch ổn định, nhắc điều chỉnh chứng từ đang có, truy nhu cầu.
--   Số ngày giữ nguyên: company_settings.mrp_fence_days (trống = không giữ), items.fence_days (trống = theo đơn vị, 0 = không giữ).
--     Trong khoảng [ngày tính, ngày tính + N − 1] hoạch định không tự đề xuất; thiếu thì đề xuất vào ngày đầu tiên sau khoảng, đánh dấu trễ.
--   Nhắc điều chỉnh: mrp_advice bật / tắt; mrp_advice_tolerance — lệch dưới số ngày này thì bỏ qua; mrp_advice_horizon — chứng từ ghi ngày muộn hơn
--     ngày cần tối đa bấy nhiêu ngày thì nhắc kéo sớm thay vì đề xuất đặt thêm (trống = không giới hạn).
--   mrp_advices: dòng nhắc của lần chạy. doc_id là orders.id (PO, PR), production_orders.id (MO), subcontract_orders.id (SC) — không ràng buộc khoá ngoại vì
--     chứng từ có thể bị xoá sau khi chạy.
--   mrp_runs.pegs: nguồn nào phục vụ nhu cầu nào tại lúc chạy.
-- =====================================================================

alter table company_settings add column mrp_fence_days int check (mrp_fence_days between 1 and 365);
alter table company_settings add column mrp_advice boolean not null default false;
alter table company_settings add column mrp_advice_tolerance int not null default 0 check (mrp_advice_tolerance between 0 and 365);
alter table company_settings add column mrp_advice_horizon int check (mrp_advice_horizon between 1 and 730);

alter table items add column fence_days int check (fence_days between 0 and 365);

alter table mrp_runs add column pegs jsonb;

create table mrp_advices (
    id            serial primary key,
    run_id        int           not null references mrp_runs(id) on delete cascade,
    item_id       int           not null references items(id) on delete cascade,
    action        varchar(8)    not null check (action in ('in', 'out', 'overdue', 'reduce', 'cancel')),
    doc_kind      varchar(2)    not null check (doc_kind in ('PO', 'PR', 'MO', 'SC')),
    doc_id        int           not null,
    line_id       int           not null,
    quantity      numeric(18,3) not null,
    new_quantity  numeric(18,3) not null check (new_quantity >= 0),
    old_date      date          not null,
    new_date      date,
    reason        varchar(500)  not null,
    applied_at    timestamptz,
    applied_by    int
);
create index ix_mrp_advices_run on mrp_advices (run_id);
