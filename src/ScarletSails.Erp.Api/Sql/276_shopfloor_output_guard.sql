-- =====================================================================
-- 276_shopfloor_output_guard: sửa trigger chặn tháng sản lượng đã chốt (275). Khi xoá báo cáo công đoạn, dòng sản lượng bị xoá theo (cascade) lúc
-- báo cáo đã mất nên không tìm được đơn vị qua báo cáo: lấy đơn vị qua công nhân.
-- =====================================================================

create or replace function production_report_workers_guard() returns trigger language plpgsql as $$
declare
    r record;
    c int;
    code varchar(50);
begin
    r := case when tg_op = 'DELETE' then old else new end;
    select k.company_id, k.code into c, code from shopfloor_workers k where k.id = r.worker_id;
    if c is not null and exists(select 1 from shopfloor_output_closes x where x.company_id = c and x.month = date_trunc('month', r.work_date)::date) then
        raise exception using errcode = 'ER001',
            message = format('Tháng sản lượng %s đã chốt: không thêm, xoá được sản lượng của công nhân trong tháng này. Lập điều chỉnh ở Sản lượng công nhân.', to_char(r.work_date, 'MM/YYYY'));
    end if;
    if tg_op = 'DELETE' and old.sent_at is not null and c is not null then
        insert into production_worker_output_voids(company_id, line_id, work_date, worker_code, pay_code) values (c, old.id, old.work_date, code, old.pay_code);
    end if;
    return r;
end $$;
