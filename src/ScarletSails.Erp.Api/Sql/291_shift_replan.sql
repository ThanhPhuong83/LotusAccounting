-- =====================================================================
-- 291_shift_replan: xếp lại giờ, ca (289) khi xưởng báo tiến độ.
--   company_settings.shift_replan: auto = tác vụ nền tự xếp lại khi có thay đổi; manual = chỉ nhắc, người lập lịch bấm Xếp giờ, ca.
--   shift_replan_events: hàng đợi thay đổi (chỉ thêm dòng, các trạm không phải chờ khoá nhau). Trigger ghi khi: báo cáo công đoạn thêm / sửa / xoá, công đoạn kết thúc
--     hoặc mở lại, lệnh đổi tình trạng, trạm bắt đầu / tạm dừng / kết thúc lượt làm. Chỉ ghi cho đơn vị đã khai ca (có xếp giờ, ca). Lần xếp giờ, ca nào cũng xoá các dòng
--     đã thấy lúc bắt đầu.
--   production_order_operations.shift_overrun: việc đang chạy ở trạm đã chạy quá số giờ còn lại dự kiến.
-- =====================================================================
alter table company_settings add column shift_replan varchar(10) not null default 'auto' check (shift_replan in ('auto', 'manual'));
alter table production_order_operations add column shift_overrun boolean not null default false;

create table shift_replan_events (
    id         bigserial    primary key,
    company_id int          not null references companies(id) on delete cascade,
    reason     varchar(10)  not null check (reason in ('report', 'close', 'order', 'station')),
    at         timestamptz  not null default now()
);
create index ix_shift_replan_events_company on shift_replan_events (company_id, id);

create function erp_shift_replan_mark() returns trigger language plpgsql as $$
declare
    c int;
    why varchar(10);
begin
    if TG_TABLE_NAME = 'production_operation_reports' then
        select o.company_id into c from production_order_operations p join production_orders o on o.id = p.order_id
        where p.id = case when TG_OP = 'DELETE' then old.operation_id else new.operation_id end;
        why := 'report';
    elsif TG_TABLE_NAME = 'production_order_operations' then
        if old.closed is not distinct from new.closed then return null; end if;
        select company_id into c from production_orders where id = new.order_id;
        why := 'close';
    elsif TG_TABLE_NAME = 'production_orders' then
        if old.status is not distinct from new.status then return null; end if;
        c := new.company_id;
        why := 'order';
    else
        if TG_OP = 'UPDATE' and old.status is not distinct from new.status then return null; end if;
        c := new.company_id;
        why := 'station';
    end if;
    if c is not null and exists(select 1 from shopfloor_shifts where company_id = c) then
        insert into shift_replan_events(company_id, reason) values (c, why);
    end if;
    return null;
end $$;

create trigger trg_shift_replan after insert or update or delete on production_operation_reports for each row execute function erp_shift_replan_mark();
create trigger trg_shift_replan after update of closed on production_order_operations for each row execute function erp_shift_replan_mark();
create trigger trg_shift_replan after update of status on production_orders for each row execute function erp_shift_replan_mark();
create trigger trg_shift_replan after insert or update of status on shopfloor_runs for each row execute function erp_shift_replan_mark();
