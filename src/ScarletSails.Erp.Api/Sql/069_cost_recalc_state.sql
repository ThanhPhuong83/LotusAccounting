-- 069: Kiểm tra trước khi khoá sổ — theo dõi "giá xuất kho cần tính lại".
-- dirty_from: ngày sớm nhất có nhập / xuất kho thay đổi sau lần "Tính giá xuất kho" gần nhất (null = đã tính xong).
-- Ghi bằng trigger nên mọi đường (lưu, sửa, xoá, ghi / bỏ ghi sổ, nhập Excel, lắp ráp, tồn đầu kỳ) đều được tính.
-- Lúc tính giá xuất kho, ứng dụng đặt set_config('erp.cost_recalc', 'on', true) để trigger bỏ qua các dòng kho tự ghi lại.
create table cost_recalc_state (
    company_id int primary key references companies(id) on delete cascade,
    dirty_from date,
    recalc_at  timestamptz,
    recalc_by  int references users(id),
    recalc_to  date                       -- ngày cuối tháng của lần tính gần nhất
);

create function mark_cost_dirty(p_company int, p_date date) returns void language plpgsql as $$
begin
    if p_company is null or p_date is null or coalesce(current_setting('erp.cost_recalc', true), '') = 'on' then
        return;
    end if;
    -- Đọc trước, không khoá: đã đánh dấu từ ngày sớm hơn thì thôi (lưu chứng từ liên tục không phải chờ khoá dòng).
    if exists (select 1 from cost_recalc_state where company_id = p_company and dirty_from <= p_date) then
        return;
    end if;
    -- Đang xoá cả đơn vị (xoá dây chuyền): không ghi lại.
    if not exists (select 1 from companies where id = p_company) then
        return;
    end if;
    insert into cost_recalc_state(company_id, dirty_from) values (p_company, p_date)
    on conflict (company_id) do update set dirty_from = excluded.dirty_from
    where cost_recalc_state.dirty_from is null or cost_recalc_state.dirty_from > excluded.dirty_from;
end $$;

create function trg_stock_cost_dirty_ins() returns trigger language plpgsql as $$
declare r record;
begin
    for r in select company_id, min(posting_date) as d from new_rows group by company_id loop
        perform mark_cost_dirty(r.company_id, r.d);
    end loop;
    return null;
end $$;

create function trg_stock_cost_dirty_del() returns trigger language plpgsql as $$
declare r record;
begin
    for r in select company_id, min(posting_date) as d from old_rows group by company_id loop
        perform mark_cost_dirty(r.company_id, r.d);
    end loop;
    return null;
end $$;

create trigger stock_cost_dirty_ins after insert on stock_entries
    referencing new table as new_rows for each statement execute function trg_stock_cost_dirty_ins();
create trigger stock_cost_dirty_del after delete on stock_entries
    referencing old table as old_rows for each statement execute function trg_stock_cost_dirty_del();

-- Tồn đầu kỳ, phương pháp tính giá của mặt hàng, tính giá theo kho: ảnh hưởng mọi tháng từ ngày bắt đầu dùng phần mềm.
create function trg_cost_dirty_all() returns trigger language plpgsql as $$
declare cid int;
begin
    if tg_op = 'DELETE' then cid := old.company_id; else cid := new.company_id; end if;
    perform mark_cost_dirty(cid, (select start_date from companies where id = cid));
    return null;
end $$;

create function trg_company_cost_dirty() returns trigger language plpgsql as $$
begin
    perform mark_cost_dirty(new.id, new.start_date);
    return null;
end $$;

create trigger item_openings_cost_dirty after insert or update or delete on item_openings
    for each row execute function trg_cost_dirty_all();
create trigger items_cost_method_dirty after update of cost_method on items
    for each row when (old.cost_method is distinct from new.cost_method) execute function trg_cost_dirty_all();
create trigger companies_cost_by_wh_dirty after update of cost_by_warehouse on companies
    for each row when (old.cost_by_warehouse is distinct from new.cost_by_warehouse) execute function trg_company_cost_dirty();

-- Dữ liệu sẵn có: coi như cần tính lại từ ngày sớm nhất có nhập / xuất kho ở tháng chưa khoá sổ.
insert into cost_recalc_state(company_id, dirty_from)
select s.company_id, min(s.posting_date)
from stock_entries s
where not exists (select 1 from fiscal_periods f where f.company_id = s.company_id and f.is_locked
                    and f.year = extract(year from s.posting_date) and f.month = extract(month from s.posting_date))
group by s.company_id;
