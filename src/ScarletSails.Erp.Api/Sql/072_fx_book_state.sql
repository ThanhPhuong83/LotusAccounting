-- 072: Tỷ giá ghi sổ — theo dõi "cần tính lại" (đơn vị dùng tỷ giá ghi sổ).
-- Tỷ giá ghi sổ của một chứng từ ngoại tệ tính từ số dư nguyên tệ / VND đến hết ngày hạch toán của nó (kể cả chứng từ khác cùng ngày).
-- Bút toán ngoại tệ thay đổi ở ngày d (lưu lùi ngày, sửa, xoá, ghi / bỏ ghi sổ, bút toán huỷ, số dư đầu kỳ) mà đã có chứng từ ngoại tệ khác
-- từ ngày d trở đi → các chứng từ đó có thể sai → dirty_from = ngày sớm nhất. Ghi bằng trigger nên mọi đường đều được tính.
-- Lúc tính lại tỷ giá ghi sổ, ứng dụng đặt set_config('erp.fx_recalc', 'on', true) để trigger bỏ qua sổ cái tự ghi lại.
create table fx_book_state (
    company_id int primary key references companies(id) on delete cascade,
    dirty_from date,
    recalc_at  timestamptz,
    recalc_by  int references users(id)
);

-- Tìm nhanh "có chứng từ ngoại tệ từ ngày d" (điều kiện trùng với truy vấn trong mark_fx_book_dirty).
create index ix_vouchers_fc_posting on vouchers (company_id, posting_date) where currency <> 'VND';

create function mark_fx_book_dirty(p_company int, p_date date, p_vouchers bigint[]) returns void language plpgsql as $$
begin
    if p_company is null or p_date is null or coalesce(current_setting('erp.fx_recalc', true), '') = 'on' then
        return;
    end if;
    -- Đọc trước, không khoá: đã đánh dấu từ ngày sớm hơn thì thôi.
    if exists (select 1 from fx_book_state where company_id = p_company and dirty_from <= p_date) then
        return;
    end if;
    if not exists (select 1 from company_settings where company_id = p_company and fx_rate_mode = 'book') then
        return;
    end if;
    -- Chỉ khi đã có chứng từ ngoại tệ khác (không kể chứng từ tự lập cuối kỳ) từ ngày đó trở đi.
    -- Danh sách loại tự lập = VoucherTypes.All có System = true (Domain/Vouchers.cs).
    if not exists (select 1 from vouchers v
                   where v.company_id = p_company and v.currency <> 'VND' and v.posting_date >= p_date
                     and v.id <> all(coalesce(p_vouchers, '{}'::bigint[]))
                     and v.voucher_type not in ('KH', 'PB', 'GT', 'TG', 'KT', 'LV', 'KC', 'LG', 'NS', 'LN', 'TS', 'GG', 'DL')) then
        return;
    end if;
    -- Đang xoá cả đơn vị (xoá dây chuyền): không ghi lại.
    if not exists (select 1 from companies where id = p_company) then
        return;
    end if;
    insert into fx_book_state(company_id, dirty_from) values (p_company, p_date)
    on conflict (company_id) do update set dirty_from = excluded.dirty_from
    where fx_book_state.dirty_from is null or fx_book_state.dirty_from > excluded.dirty_from;
end $$;

create function trg_ledger_fx_dirty_ins() returns trigger language plpgsql as $$
declare r record;
begin
    for r in select company_id, min(posting_date) as d, array_agg(distinct voucher_id) as ids from new_rows where currency <> 'VND' group by company_id loop
        perform mark_fx_book_dirty(r.company_id, r.d, r.ids);
    end loop;
    return null;
end $$;

create function trg_ledger_fx_dirty_del() returns trigger language plpgsql as $$
declare r record;
begin
    for r in select company_id, min(posting_date) as d, array_agg(distinct voucher_id) as ids from old_rows where currency <> 'VND' group by company_id loop
        perform mark_fx_book_dirty(r.company_id, r.d, r.ids);
    end loop;
    return null;
end $$;

create trigger ledger_fx_dirty_ins after insert on ledger_entries
    referencing new table as new_rows for each statement execute function trg_ledger_fx_dirty_ins();
create trigger ledger_fx_dirty_del after delete on ledger_entries
    referencing old table as old_rows for each statement execute function trg_ledger_fx_dirty_del();

-- Số dư đầu kỳ ngoại tệ: ảnh hưởng mọi chứng từ ngoại tệ.
create function trg_opening_fx_dirty() returns trigger language plpgsql as $$
declare cid int;
begin
    if tg_op = 'DELETE' then cid := old.company_id; else cid := new.company_id; end if;
    if (tg_op <> 'INSERT' and old.currency <> 'VND') or (tg_op <> 'DELETE' and new.currency <> 'VND') then
        perform mark_fx_book_dirty(cid, (select min(posting_date) from vouchers where company_id = cid and currency <> 'VND'), '{}'::bigint[]);
    end if;
    return null;
end $$;

create trigger opening_fx_dirty after insert or update or delete on opening_balances
    for each row execute function trg_opening_fx_dirty();
