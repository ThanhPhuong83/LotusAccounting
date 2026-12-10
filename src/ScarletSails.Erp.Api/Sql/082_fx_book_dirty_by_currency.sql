-- 082: Tỷ giá ghi sổ — dấu "cần tính lại" chỉ bật khi có chứng từ ngoại tệ khác CÙNG LOẠI TIỀN từ ngày đó trở đi.
-- Tỷ giá ghi sổ lấy số dư theo tài khoản + loại tiền (VoucherService.ApplyBookRatesAsync): đổi bút toán USD không làm sai chứng từ EUR.
-- Trước đây (072 / 077) chỉ xét "có chứng từ ngoại tệ khác" — lưu chứng từ EUR lùi ngày cũng đánh dấu khi chỉ có chứng từ USD về sau.
-- Không thu hẹp theo tài khoản: chuyển tiền giữa hai tài khoản ngoại tệ lấy VND bên Có cho bên Nợ → sai số lan sang tài khoản khác.
-- Phần còn lại giữ như 077 (khoá phiên tính 77002, dòng chờ fx_book_pending khi đang tính).
create function mark_fx_book_dirty(p_company int, p_date date, p_vouchers bigint[], p_currency text) returns void language plpgsql as $$
declare running boolean;
begin
    if p_company is null or p_date is null or coalesce(current_setting('erp.fx_recalc', true), '') = 'on' then
        return;
    end if;
    -- Khoá chia sẻ không lấy được = đang có phiên "Tính lại tỷ giá ghi sổ" của đơn vị.
    running := not pg_try_advisory_xact_lock_shared(77002, p_company);
    -- Đọc trước, không khoá: đã đánh dấu từ ngày sớm hơn thì thôi.
    if not running and exists (select 1 from fx_book_state where company_id = p_company and dirty_from <= p_date) then
        return;
    end if;
    if not exists (select 1 from company_settings where company_id = p_company and fx_rate_mode = 'book') then
        return;
    end if;
    -- Chỉ khi đã có chứng từ khác cùng loại tiền (không kể chứng từ tự lập cuối kỳ) từ ngày đó trở đi.
    -- Danh sách loại tự lập = VoucherTypes.All có System = true (Domain/Vouchers.cs).
    if not exists (select 1 from vouchers v
                   where v.company_id = p_company and v.currency <> 'VND' and v.posting_date >= p_date
                     and trim(v.currency) = trim(p_currency)
                     and v.id <> all(coalesce(p_vouchers, '{}'::bigint[]))
                     and v.voucher_type not in ('KH', 'PB', 'GT', 'TG', 'KT', 'LV', 'KC', 'LG', 'NS', 'LN', 'TS', 'GG', 'DL')) then
        return;
    end if;
    -- Đang xoá cả đơn vị (xoá dây chuyền): không ghi lại.
    if not exists (select 1 from companies where id = p_company) then
        return;
    end if;
    if running then
        insert into fx_book_pending(company_id, d) values (p_company, p_date);
        return;
    end if;
    insert into fx_book_state(company_id, dirty_from) values (p_company, p_date)
    on conflict (company_id) do update set dirty_from = excluded.dirty_from
    where fx_book_state.dirty_from is null or fx_book_state.dirty_from > excluded.dirty_from;
end $$;

create or replace function trg_ledger_fx_dirty_ins() returns trigger language plpgsql as $$
declare r record;
begin
    for r in select company_id, trim(currency) as cur, min(posting_date) as d, array_agg(distinct voucher_id) as ids
             from new_rows where currency <> 'VND' group by company_id, trim(currency) loop
        perform mark_fx_book_dirty(r.company_id, r.d, r.ids, r.cur);
    end loop;
    return null;
end $$;

create or replace function trg_ledger_fx_dirty_del() returns trigger language plpgsql as $$
declare r record;
begin
    for r in select company_id, trim(currency) as cur, min(posting_date) as d, array_agg(distinct voucher_id) as ids
             from old_rows where currency <> 'VND' group by company_id, trim(currency) loop
        perform mark_fx_book_dirty(r.company_id, r.d, r.ids, r.cur);
    end loop;
    return null;
end $$;

-- Số dư đầu kỳ ngoại tệ: ảnh hưởng mọi chứng từ cùng loại tiền (sửa đổi loại tiền → cả loại cũ lẫn loại mới).
create or replace function trg_opening_fx_dirty() returns trigger language plpgsql as $$
declare cid int; cur text;
begin
    if tg_op = 'DELETE' then cid := old.company_id; else cid := new.company_id; end if;
    for cur in
        select distinct c from (
            select trim(old.currency) as c where tg_op <> 'INSERT'
            union all
            select trim(new.currency) where tg_op <> 'DELETE'
        ) x where c <> 'VND'
    loop
        perform mark_fx_book_dirty(cid,
            (select min(posting_date) from vouchers where company_id = cid and currency <> 'VND' and trim(currency) = cur), '{}'::bigint[], cur);
    end loop;
    return null;
end $$;

drop function mark_fx_book_dirty(int, date, bigint[]);
